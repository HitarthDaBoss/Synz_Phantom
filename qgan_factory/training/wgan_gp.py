"""
WGAN-GP training loop for Synz Phantom.

Direct port of train_crystal.py with these substitutions:
  - pickle dataset → CICIDS2017/UNSW-NB15 CSV or synthetic dummy data
  - data_dim = 90 → 384
  - label_dim = 28 → 16
  - cell MSE on [:6] → network MSE on [:256]
  - All training dynamics preserved: n_critic=3, lambda_gp=10, LR decay, plateau detection
"""

import os
import csv
import math
import json
from typing import Optional
import torch
import torch.nn as nn
from torch.utils.data import DataLoader, TensorDataset
from torch.optim import Adam

from ..models.phantom_generator import PQWGAN_CC_Phantom
from ..models.classical_ablation import Classical_CC_Phantom
from .losses import compute_gradient_penalty


# ─────────────────────────────────────────────────────────────────────────────
# Training Watchdog
# ─────────────────────────────────────────────────────────────────────────────

class TrainingWatchdog:
    """
    Health monitor that checks every batch for signs of training failure.
    On failure:
      1. Saves a crash checkpoint + diagnostics JSON to out_folder/CRASH/
      2. Raises RuntimeError to immediately halt the training loop.

    Checks performed each batch:
      - NaN or Inf in any loss value
      - Wasserstein distance explosion (|W| > w_explosion_thresh)
      - Generator loss explosion (|G| > g_explosion_thresh)

    Tunable thresholds (class defaults are conservative):
      w_explosion_thresh  : 500.0  (W > 500 almost always means GP has collapsed)
      g_explosion_thresh  : 1000.0
    """

    def __init__(self,
                 out_folder: str,
                 w_explosion_thresh: float = 500.0,
                 g_explosion_thresh: float = 1000.0):
        self.out_folder        = out_folder
        self.w_explosion_thresh = w_explosion_thresh
        self.g_explosion_thresh = g_explosion_thresh
        self._crash_dir        = os.path.join(out_folder, "CRASH")

    def check(self,
              epoch: int,
              batch: int,
              losses: dict,
              generator,
              critic,
              extra_info: Optional[dict] = None):
        """
        Call once per batch after all losses are computed.

        Args:
            epoch, batch : current position in training
            losses       : dict with keys matching epoch_losses
            generator    : nn.Module — saved on crash for inspection
            critic       : nn.Module — saved on crash for inspection
            extra_info   : optional extra dict merged into the crash report
        """
        failures = []

        for name, val in losses.items():
            if val is None:
                continue
            if math.isnan(val):
                failures.append(f"{name} is NaN")
            elif math.isinf(val):
                failures.append(f"{name} is Inf ({val:+.1f})")

        w = losses.get("wasserstein", 0.0) or 0.0
        if abs(w) > self.w_explosion_thresh:
            failures.append(
                f"Wasserstein exploded: {w:.2f} (threshold={self.w_explosion_thresh})"
            )

        g = losses.get("total_g_loss", 0.0) or 0.0
        if abs(g) > self.g_explosion_thresh:
            failures.append(
                f"Generator loss exploded: {g:.2f} (threshold={self.g_explosion_thresh})"
            )

        if not failures:
            return  # All good

        # ── Failure detected — save crash bundle ──────────────────────────
        os.makedirs(self._crash_dir, exist_ok=True)
        tag = f"epoch{epoch}_batch{batch}"

        crash_report = {
            "epoch":   epoch,
            "batch":   batch,
            "reasons": failures,
            "losses":  losses,
        }
        if extra_info:
            crash_report.update(extra_info)

        # Save diagnostics JSON
        report_path = os.path.join(self._crash_dir, f"crash_report_{tag}.json")
        with open(report_path, "w") as fh:
            json.dump(crash_report, fh, indent=2)

        # Save model state for inspection
        ckpt_path = os.path.join(self._crash_dir, f"crash_checkpoint_{tag}.pt")
        torch.save({
            "generator": generator.state_dict(),
            "critic":    critic.state_dict(),
            "epoch":     epoch,
            "batch":     batch,
        }, ckpt_path)

        # Print a loud banner
        banner = "=" * 65
        print(f"\n{banner}", flush=True)
        print(f"  WATCHDOG ALERT — Training halted at Epoch {epoch} Batch {batch}", flush=True)
        for reason in failures:
            print(f"  ! {reason}", flush=True)
        print(f"  Crash report  → {report_path}", flush=True)
        print(f"  Crash ckpt    → {ckpt_path}", flush=True)
        print(f"  Resume with:  --resume_checkpoint {ckpt_path}", flush=True)
        print(f"{banner}\n", flush=True)

        raise RuntimeError(
            f"Training watchdog triggered at epoch {epoch} batch {batch}: {'; '.join(failures)}"
        )


def train(args):
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    print(f"Using device: {device}")

    # Initialize to safe defaults — guaranteed to be assigned by any branch below
    dataloader: Optional[DataLoader] = None
    shard_paths: list = []

    # ── Dataset ──────────────────────────────────────────────────────────
    if args.dummy:
        print("Generating dummy synthetic dataset...")
        from ..data.synthesize_baseline import generate_dummy_data
        train_data, train_labels = generate_dummy_data(
            n_samples=args.n_samples, data_dim=384, label_dim=16
        )
        dataset = TensorDataset(train_data, train_labels)
        dataloader = DataLoader(dataset, batch_size=args.batch_size, shuffle=True,
                                num_workers=0, pin_memory=(device.type == "cuda"))

    elif getattr(args, 'master', False):
        # ── Shard-streaming mode (real multi-dataset training) ──────────
        # Load the manifest to discover shard paths. During each epoch we
        # iterate through shards sequentially, building a fresh DataLoader
        # for each shard so we never hold more than one ~9GB shard in VRAM.
        print("[Master Dataset] Loading shard manifest...")
        from ..data.loaders import load_master_dataset  # noqa: F401
        master_path = getattr(args, 'master_path', 'qgan_factory/data/synz_master_dataset.pt')
        manifest = torch.load(master_path, weights_only=False)
        if 'shards' in manifest:
            shard_paths = manifest['shards']  # list[str]
            total_samples = manifest.get('total_samples', '?')
            print(f"  Manifest loaded: {len(shard_paths)} shards, ~{total_samples:,} total samples")
            for sp in shard_paths:
                print(f"    Shard: {os.path.basename(sp)}")
            # dataloader stays None — shard streaming handled in epoch loop
        else:
            # Legacy single-tensor format — load everything once
            shard_paths = []
            train_data, train_labels = manifest['data'], manifest['labels']
            print(f"  Legacy format: {len(train_data):,} samples")
            dataset = TensorDataset(train_data, train_labels)
            dataloader = DataLoader(dataset, batch_size=args.batch_size, shuffle=True,
                                    num_workers=0, pin_memory=(device.type == "cuda"))

    else:
        print(f"Loading dataset from {args.dataset_path}")
        from ..data.loaders import load_cicids_dataset
        train_data, train_labels = load_cicids_dataset(
            args.dataset_path, data_dim=384, label_dim=16
        )
        dataset = TensorDataset(train_data, train_labels)
        dataloader = DataLoader(dataset, batch_size=args.batch_size, shuffle=True,
                                num_workers=0, pin_memory=(device.type == "cuda"))


    data_dim = 384  # 256 network + 128 cpu
    label_dim = 16  # 8 protocol + 8 anomaly
    z_dim = args.z_dim
    network_dim = 256

    # ── Model ────────────────────────────────────────────────────────────
    gen_input_dim = z_dim + label_dim
    print(f"Initializing {'Classical' if args.classical else 'Quantum'} Phantom Model...")

    if args.classical:
        gan = Classical_CC_Phantom(
            input_dim_g=gen_input_dim,
            output_dim=data_dim,
            input_dim_d=data_dim,
            hidden_features=args.hidden_features,
            hidden_layers=args.hidden_layers,
            network_dim=network_dim,
            cpu_dim=128,
        )
    else:
        gan = PQWGAN_CC_Phantom(
            input_dim_g=gen_input_dim,
            output_dim=data_dim,
            input_dim_d=data_dim,
            hidden_features=args.hidden_features,
            hidden_layers=args.hidden_layers,
            spectrum_layer=args.spectrum_layer,
            use_noise=args.use_noise,
            network_dim=network_dim,
            cpu_dim=128,
        )

    generator = gan.generator.to(device)
    critic = gan.critic.to(device)

    # ── Optimizers ───────────────────────────────────────────────────────
    # Per crystal spec: lr_critic=0.00005, lr_generator=0.000025
    optimizer_C = Adam(critic.parameters(), lr=args.lr_d, betas=(0.0, 0.9))
    optimizer_G = Adam(generator.parameters(), lr=args.lr_g, betas=(0.0, 0.9))

    lambda_gp = 10
    n_critic = 3
    # Network MSE: pushes generated flow features toward real distribution
    # Analogous to crystal's cell MSE warmup
    lambda_network = args.lambda_network
    warmup_network = 30  # epochs before full network weight

    # ── Loss tracking ────────────────────────────────────────────────────
    epoch_losses = {
        "epoch": [],
        "d_loss": [],
        "wasserstein": [],
        "diagnostic_real": [],
        "diagnostic_fake": [],
        "network_loss": [],
        "total_g_loss": [],
    }
    
    bce_loss = nn.BCEWithLogitsLoss()

    start_epoch = 0
    if args.resume_checkpoint and os.path.exists(args.resume_checkpoint):
        print(f"Resuming from {args.resume_checkpoint}...")
        ckpt = torch.load(args.resume_checkpoint, map_location=device)
        generator.load_state_dict(ckpt["generator"])
        critic.load_state_dict(ckpt["critic"])
        start_epoch = ckpt["epoch"] + 1
        print(f"Resumed at epoch {start_epoch}")

    # ── Determine if we're in shard-streaming mode ───────────────────────────
    use_shards = getattr(args, 'master', False) and dataloader is None

    # ── Instantiate watchdog ─────────────────────────────────────────────────
    watchdog = TrainingWatchdog(
        out_folder=args.out_folder,
        w_explosion_thresh=500.0,
        g_explosion_thresh=1000.0,
    )

    for epoch in range(start_epoch, args.n_epochs):
        ep_d = ep_w = ep_qr = ep_qf = ep_net = ep_g = 0.0
        network_w = min(1.0, epoch / max(warmup_network, 1)) * lambda_network
        n_d = n_g = 0

        # ── Build shard iterator (streams one shard at a time) ───────────
        def get_batch_iterator():
            if use_shards and shard_paths:
                # Shuffle shard order each epoch for better generalization
                import random
                shuffled_shards = list(shard_paths)  # shard_paths is a list[str] here
                random.shuffle(shuffled_shards)
                for sp in shuffled_shards:
                    print(f"  [Shard] Loading {os.path.basename(sp)}...", flush=True)
                    try:
                        shard = torch.load(sp, weights_only=False, map_location="cpu")
                    except Exception as e:
                        print(f"  [WARN] Failed to load shard {sp}: {e}")
                        continue
                    shard_ds = TensorDataset(shard["data"], shard["labels"])
                    shard_dl = DataLoader(
                        shard_ds, batch_size=args.batch_size, shuffle=True,
                        num_workers=0, pin_memory=(device.type == "cuda")
                    )
                    yield from shard_dl
                    del shard, shard_ds, shard_dl  # free RAM before next shard
            elif dataloader is not None:
                yield from dataloader
            else:
                raise RuntimeError(
                    "No dataloader or shard paths available. "
                    "Pass --dummy, --master, or --dataset_path."
                )

        batch_iter = get_batch_iterator()
        for i, (real_data, labels) in enumerate(batch_iter):
            real_data = real_data.to(device)
            labels = labels.to(device)
            bs = real_data.shape[0]

            # ── Critic step ──────────────────────────────────────────────
            optimizer_C.zero_grad()

            z = torch.randn(bs, z_dim).to(device)
            gen_input = torch.cat([z, labels], dim=1)

            fake_data = generator(gen_input).detach()  # no G gradients here

            d_real, diag_real = critic(real_data)
            d_fake, diag_fake = critic(fake_data)

            gp = compute_gradient_penalty(
                critic, real_data, fake_data, device
            )
            l_critic = torch.mean(d_fake) - torch.mean(d_real)
            wasserstein = torch.mean(d_real) - torch.mean(d_fake)  # logged

            # AC-WGAN Classification loss on REAL data
            l_diag_real = bce_loss(diag_real, labels)

            # Total D loss
            d_loss = l_critic + lambda_gp * gp + l_diag_real

            d_loss.backward()
            optimizer_C.step()

            ep_d += d_loss.item()
            ep_w += wasserstein.item()
            ep_qr += l_diag_real.item()
            n_d += 1

            # ── Generator step (every n_critic critic steps) ─────────────
            if i % n_critic == 0:
                optimizer_G.zero_grad()

                z = torch.randn(bs, z_dim).to(device)
                gen_input = torch.cat([z, labels], dim=1)
                fake_data = generator(gen_input)

                d_fake_for_g, diag_fake_for_g = critic(fake_data)
                g_wgan = -torch.mean(d_fake_for_g)

                # AC-WGAN Classification loss on FAKE data
                l_diag_fake = bce_loss(diag_fake_for_g, labels)

                # Network structure MSE: penalise deviation of generated
                # flow features (first 256 outputs) from real distribution.
                # Ramps up over warmup_network epochs so WGAN stabilises first.
                l_network = nn.functional.mse_loss(
                    fake_data[:, :network_dim], real_data[:, :network_dim]
                )

                # Total G loss: WGAN + composition + network structure
                g_loss = g_wgan + l_diag_fake + network_w * l_network

                g_loss.backward()
                optimizer_G.step()

                ep_qf += l_diag_fake.item()
                ep_net += l_network.item()
                ep_g += g_loss.item()
                n_g += 1

                # ── Watchdog: check after every G step ──────────────────
                watchdog.check(
                    epoch=epoch, batch=i,
                    losses={
                        "d_loss":       d_loss.item(),
                        "wasserstein":  wasserstein.item(),
                        "diag_real":    l_diag_real.item(),
                        "diag_fake":    l_diag_fake.item(),
                        "network_loss": l_network.item(),
                        "total_g_loss": g_loss.item(),
                    },
                    generator=generator,
                    critic=critic,
                )

                if i % 100 == 0:
                    n_batches = "?" if use_shards else (len(dataloader) if dataloader is not None else "?")
                    print(
                        f"[Epoch {epoch}/{args.n_epochs}] [Batch {i}/{n_batches}] "
                        f"[D: {d_loss.item():.3f}] [W: {wasserstein.item():.3f}] "
                        f"[Diag_real: {l_diag_real.item():.3f}] [Diag_fake: {l_diag_fake.item():.3f}] "
                        f"[Net: {l_network.item():.4f}] [net_w: {network_w:.2f}]",
                        flush=True
                    )
            else:
                # ── Watchdog: critic-only batches (no G step) ───────────
                watchdog.check(
                    epoch=epoch, batch=i,
                    losses={
                        "d_loss":      d_loss.item(),
                        "wasserstein": wasserstein.item(),
                        "diag_real":   l_diag_real.item(),
                        "total_g_loss": None,
                    },
                    generator=generator,
                    critic=critic,
                )

        # ── Checkpoint ───────────────────────────────────────────────────
        if epoch % args.save_interval == 0:
            save_path = os.path.join(args.out_folder, f"checkpoint_{epoch}.pt")
            torch.save(
                {
                    "generator": generator.state_dict(),
                    "critic": critic.state_dict(),
                    "epoch": epoch,
                },
                save_path,
            )
            print(f"Saved checkpoint to {save_path}")

        # ── LR decay — matches crystal: lr *= 0.99 every 10 epochs ──────
        if (epoch + 1) % 10 == 0:
            for opt_x in [optimizer_C, optimizer_G]:
                for pg in opt_x.param_groups:
                    pg["lr"] *= 0.99

        epoch_losses["epoch"].append(epoch)
        epoch_losses["d_loss"].append(ep_d / max(1, n_d))
        epoch_losses["wasserstein"].append(ep_w / max(1, n_d))
        epoch_losses["diagnostic_real"].append(ep_qr / max(1, n_d))
        epoch_losses["diagnostic_fake"].append(ep_qf / max(1, n_g))
        epoch_losses["network_loss"].append(ep_net / max(1, n_g))
        epoch_losses["total_g_loss"].append(ep_g / max(1, n_g))

        # ── Plateau detection ────────────────────────────────────────────
        if args.plateau_window > 0 and len(epoch_losses["wasserstein"]) >= args.plateau_window:
            recent_w = epoch_losses["wasserstein"][-args.plateau_window :]
            w_range = max(recent_w) - min(recent_w)
            if w_range < args.plateau_tol:
                flag_path = os.path.join(args.out_folder, "PLATEAU_FLAG.txt")
                msg = (
                    f"[PLATEAU] Epoch {epoch}: W-loss range={w_range:.5f} "
                    f"over last {args.plateau_window} epochs (tol={args.plateau_tol}). "
                    f"W_mean={sum(recent_w)/len(recent_w):.4f}"
                )
                print(f"\n{'!'*60}", flush=True)
                print(msg, flush=True)
                print(f"{'!'*60}\n", flush=True)
                with open(flag_path, "w") as _fp:
                    _fp.write(msg + "\n")
            else:
                flag_path = os.path.join(args.out_folder, "PLATEAU_FLAG.txt")
                if os.path.exists(flag_path):
                    os.remove(flag_path)

        # ── Save loss CSV ────────────────────────────────────────────────────
        csv_path = os.path.join(args.out_folder, "training_loss_history.csv")
        with open(csv_path, "w", newline="") as f:
            writer = csv.writer(f)
            writer.writerow(
                [
                    "epoch", "d_loss", "wasserstein", "diagnostic_real",
                    "diagnostic_fake", "network_loss", "total_g_loss",
                ]
            )
            for j in range(len(epoch_losses["epoch"])):
                writer.writerow(
                    [
                        epoch_losses["epoch"][j],
                        epoch_losses["d_loss"][j],
                        epoch_losses["wasserstein"][j],
                        epoch_losses["diagnostic_real"][j],
                        epoch_losses["diagnostic_fake"][j],
                        epoch_losses["network_loss"][j],
                        epoch_losses["total_g_loss"][j],
                    ]
                )
        print(f"Saved training loss history to {csv_path}")
