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
import torch
import torch.nn as nn
from torch.utils.data import DataLoader, TensorDataset
from torch.optim import Adam

from ..models.phantom_generator import PQWGAN_CC_Phantom
from ..models.classical_ablation import Classical_CC_Phantom
from ..models.qhead import PhantomQHead
from .losses import compute_gradient_penalty


def train(args):
    device = torch.device("cuda" if torch.cuda.is_available() else "cpu")
    print(f"Using device: {device}")

    # ── Dataset ──────────────────────────────────────────────────────────
    if args.dummy:
        print("Generating dummy synthetic dataset...")
        from ..data.synthesize_baseline import generate_dummy_data
        train_data, train_labels = generate_dummy_data(
            n_samples=args.n_samples, data_dim=384, label_dim=16
        )
    else:
        print(f"Loading dataset from {args.dataset_path}")
        from ..data.loaders import load_cicids_dataset
        train_data, train_labels = load_cicids_dataset(
            args.dataset_path, data_dim=384, label_dim=16
        )

    dataset = TensorDataset(train_data, train_labels)
    dataloader = DataLoader(dataset, batch_size=args.batch_size, shuffle=True)

    data_dim = 384  # 256 network + 128 cpu
    label_dim = 16  # 8 protocol + 8 anomaly
    z_dim = args.z_dim
    network_dim = 256

    # ── Model ────────────────────────────────────────────────────────────
    gen_input_dim = z_dim + label_dim
    critic_input_dim = data_dim + label_dim
    print(f"Initializing {'Classical' if args.classical else 'Quantum'} Phantom Model...")

    if args.classical:
        gan = Classical_CC_Phantom(
            input_dim_g=gen_input_dim,
            output_dim=data_dim,
            input_dim_d=critic_input_dim,
            hidden_features=args.hidden_features,
            hidden_layers=args.hidden_layers,
            network_dim=network_dim,
            cpu_dim=128,
        )
    else:
        gan = PQWGAN_CC_Phantom(
            input_dim_g=gen_input_dim,
            output_dim=data_dim,
            input_dim_d=critic_input_dim,
            hidden_features=args.hidden_features,
            hidden_layers=args.hidden_layers,
            spectrum_layer=args.spectrum_layer,
            use_noise=args.use_noise,
            network_dim=network_dim,
            cpu_dim=128,
        )

    generator = gan.generator.to(device)
    critic = gan.critic.to(device)
    q_head = PhantomQHead(data_dim=data_dim).to(device)

    # ── Optimizers ───────────────────────────────────────────────────────
    # Per crystal spec: lr_critic=0.00005, lr_generator=0.000025
    optimizer_C = Adam(critic.parameters(), lr=args.lr_d, betas=(0.0, 0.9))
    optimizer_Q = Adam(q_head.parameters(), lr=args.lr_d, betas=(0.0, 0.9))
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
        "q_real_loss": [],
        "q_fake_loss": [],
        "network_loss": [],
        "total_g_loss": [],
    }

    start_epoch = 0
    if args.resume_checkpoint and os.path.exists(args.resume_checkpoint):
        print(f"Resuming from {args.resume_checkpoint}...")
        ckpt = torch.load(args.resume_checkpoint, map_location=device)
        generator.load_state_dict(ckpt["generator"])
        critic.load_state_dict(ckpt["critic"])
        q_head.load_state_dict(ckpt["q_head"])
        start_epoch = ckpt["epoch"] + 1
        print(f"Resumed at epoch {start_epoch}")

    for epoch in range(start_epoch, args.n_epochs):
        ep_d = ep_w = ep_qr = ep_qf = ep_net = ep_g = 0.0
        network_w = min(1.0, epoch / max(warmup_network, 1)) * lambda_network
        n_d = n_g = 0

        for i, (real_data, labels) in enumerate(dataloader):
            real_data = real_data.to(device)
            labels = labels.to(device)
            bs = real_data.shape[0]

            # ── Critic step ──────────────────────────────────────────────
            optimizer_C.zero_grad()
            optimizer_Q.zero_grad()

            z = torch.randn(bs, z_dim).to(device)
            gen_input = torch.cat([z, labels], dim=1)

            fake_data = generator(gen_input).detach()  # no G gradients here

            real_cond = torch.cat([real_data, labels], dim=1)
            fake_cond = torch.cat([fake_data, labels], dim=1)
            d_real = critic(real_cond)
            d_fake = critic(fake_cond)

            gp = compute_gradient_penalty(
                critic, real_data, fake_data, labels, device
            )
            l_critic = torch.mean(d_fake) - torch.mean(d_real)
            wasserstein = torch.mean(d_real) - torch.mean(d_fake)  # logged

            # Q-Head composition loss on REAL data
            l_q_real = q_head.q_real_loss(real_data, labels)

            # Total D loss — matches crystal pattern
            d_loss = l_critic + lambda_gp * gp + 0.001 * l_q_real

            d_loss.backward()
            optimizer_C.step()
            optimizer_Q.step()

            ep_d += d_loss.item()
            ep_w += wasserstein.item()
            ep_qr += l_q_real.item()
            n_d += 1

            # ── Generator step (every n_critic critic steps) ─────────────
            if i % n_critic == 0:
                optimizer_G.zero_grad()

                z = torch.randn(bs, z_dim).to(device)
                gen_input = torch.cat([z, labels], dim=1)
                fake_data = generator(gen_input)

                fake_cond = torch.cat([fake_data, labels], dim=1)
                d_fake_for_g = critic(fake_cond)
                g_wgan = -torch.mean(d_fake_for_g)

                # Q-Head composition loss on FAKE data
                l_q_fake = q_head.q_fake_loss(fake_data, labels)

                # Network structure MSE: penalise deviation of generated
                # flow features (first 256 outputs) from real distribution.
                # Ramps up over warmup_network epochs so WGAN stabilises first.
                l_network = nn.functional.mse_loss(
                    fake_data[:, :network_dim], real_data[:, :network_dim]
                )

                # Total G loss: WGAN + composition + network structure
                g_loss = g_wgan + l_q_fake + network_w * l_network

                g_loss.backward()
                optimizer_G.step()

                ep_qf += l_q_fake.item()
                ep_net += l_network.item()
                ep_g += g_loss.item()
                n_g += 1

                if i % 10 == 0:
                    print(
                        f"[Epoch {epoch}/{args.n_epochs}] [Batch {i}/{len(dataloader)}] "
                        f"[D: {d_loss.item():.3f}] [W: {wasserstein.item():.3f}] "
                        f"[Q_real: {l_q_real.item():.3f}] [Q_fake: {l_q_fake.item():.3f}] "
                        f"[Net: {l_network.item():.4f}] [net_w: {network_w:.2f}]"
                    )

        # ── Checkpoint ───────────────────────────────────────────────────
        if epoch % args.save_interval == 0:
            save_path = os.path.join(args.out_folder, f"checkpoint_{epoch}.pt")
            torch.save(
                {
                    "generator": generator.state_dict(),
                    "critic": critic.state_dict(),
                    "q_head": q_head.state_dict(),
                    "epoch": epoch,
                },
                save_path,
            )
            print(f"Saved checkpoint to {save_path}")

        # ── LR decay — matches crystal: lr *= 0.99 every 10 epochs ──────
        if (epoch + 1) % 10 == 0:
            for opt_x in [optimizer_C, optimizer_Q, optimizer_G]:
                for pg in opt_x.param_groups:
                    pg["lr"] *= 0.99

        epoch_losses["epoch"].append(epoch)
        epoch_losses["d_loss"].append(ep_d / max(1, n_d))
        epoch_losses["wasserstein"].append(ep_w / max(1, n_d))
        epoch_losses["q_real_loss"].append(ep_qr / max(1, n_d))
        epoch_losses["q_fake_loss"].append(ep_qf / max(1, n_g))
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
                "epoch", "d_loss", "wasserstein", "q_real_loss",
                "q_fake_loss", "network_loss", "total_g_loss",
            ]
        )
        for i in range(len(epoch_losses["epoch"])):
            writer.writerow(
                [
                    epoch_losses["epoch"][i],
                    epoch_losses["d_loss"][i],
                    epoch_losses["wasserstein"][i],
                    epoch_losses["q_real_loss"][i],
                    epoch_losses["q_fake_loss"][i],
                    epoch_losses["network_loss"][i],
                    epoch_losses["total_g_loss"][i],
                ]
            )
    print(f"Saved training loss history to {csv_path}")
