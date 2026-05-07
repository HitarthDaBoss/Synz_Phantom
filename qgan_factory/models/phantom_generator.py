"""
Split-Head Quantum Generator and Classical Critic for Synz Phantom.

Adapted from PQWGAN_CC_Crystal (QINR-QGAN-Crystal/models/QINR_Crystal.py).

Architecture mapping:
  Crystal                          → Phantom
  cell_head   (256 → 64 → 6)      → network_head (256 → 512 → 256)
  atom_head   (256 → 512 → 84)    → cpu_head     (256 → 256 → 128)
  Total output: 90                 → Total output: 384
"""

import torch
import torch.nn as nn
import torch.nn.functional as F

from .quantum_layers import HybridLayer


class PQWGAN_CC_Phantom:
    """
    Top-level GAN container (not nn.Module — same pattern as PQWGAN_CC_Crystal).

    Holds the Split-Head Generator and Classical Critic as separate models
    with independent optimizers (WGAN-GP requires this).
    """

    def __init__(
        self,
        input_dim_g,
        output_dim,
        input_dim_d,
        hidden_features=6,
        hidden_layers=2,
        spectrum_layer=2,
        use_noise=0.0,
        network_dim=256,
        cpu_dim=128,
    ):
        self.output_dim = output_dim  # 256 + 128 = 384
        self.critic = ClassicalCritic(input_dim_d)
        self.generator = SplitHeadGenerator(
            input_dim_g,
            hidden_features,
            hidden_layers,
            output_dim,
            spectrum_layer,
            use_noise,
            network_dim,
            cpu_dim,
        )


class SplitHeadGenerator(nn.Module):
    """
    Split-head quantum generator — adapted from Hybridren in QINR_Crystal.py.

    Crystal version:
      trunk → cell_head(6) + atom_head(84) → cat → (batch, 90)

    Phantom version:
      trunk → network_head(256) + cpu_head(128) → cat → (batch, 384)

    Starting with 1D tabular vectors (not 2D images) to keep the quantum
    trunk's parameter space manageable — crystal was optimized for 90-dim
    output, so 384 is a 4x scale-up, not the 45x that (64,64) would be.

    Network head (256): flow statistics — packet sizes, inter-arrival times,
      TCP flag counts, flow duration, etc. (global structure = cell params)
    CPU head (128): microsecond latencies, cache-miss rates, register states
      (local detail = atom positions)
    """

    def __init__(
        self,
        in_features,
        hidden_features,
        hidden_layers,
        out_features,
        spectrum_layer,
        use_noise,
        network_dim=256,
        cpu_dim=128,
    ):
        super().__init__()
        self.network_dim = network_dim
        self.cpu_dim = cpu_dim

        # ── Shared quantum trunk ─────────────────────────────────────────
        trunk = [
            HybridLayer(
                in_features, hidden_features, spectrum_layer, use_noise, idx=1
            )
        ]
        for i in range(hidden_layers):
            trunk.append(
                HybridLayer(
                    hidden_features,
                    hidden_features,
                    spectrum_layer,
                    use_noise,
                    idx=i + 2,
                )
            )
        # Project quantum output to shared 256-dim representation
        trunk += [
            nn.Linear(hidden_features, 128),
            nn.LeakyReLU(0.2),
            nn.Linear(128, 256),
            nn.LeakyReLU(0.2),
        ]
        self.trunk = nn.Sequential(*trunk)

        # ── Network head (256 outputs: flow statistics) ──────────────────
        # Global structure — analogous to cell params in crystal QGAN
        self.network_head = nn.Sequential(
            nn.Linear(256, 512),
            nn.LeakyReLU(0.2),
            nn.Linear(512, network_dim),
            nn.Sigmoid(),
        )

        # ── CPU head (128 outputs: latency vectors) ─────────────────────
        # Local detail — analogous to atom positions in crystal QGAN
        self.cpu_head = nn.Sequential(
            nn.Linear(256, 256),
            nn.LeakyReLU(0.2),
            nn.Linear(256, cpu_dim),
            nn.Sigmoid(),
        )

    def forward(self, coords):
        coords = coords.clone().detach().requires_grad_(True)
        shared = self.trunk(coords)  # (batch, 256)
        network = self.network_head(shared)  # (batch, 256)
        cpu = self.cpu_head(shared)  # (batch, 128)
        return torch.cat([network, cpu], dim=1)  # (batch, 384)


class ClassicalCritic(nn.Module):
    """
    Classical Wasserstein critic — ported from QINR_Crystal.py ClassicalCritic.

    FC: input_dim → 512 → 256 → 1, LeakyReLU(0.2).
    No sigmoid — raw Wasserstein score (unbounded).

    For Phantom: input_dim = data_dim(384) + label_dim(16) = 400
    For Crystal: input_dim = data_dim(90) + label_dim(28) = 118
    """

    def __init__(self, input_dim):
        super().__init__()
        self.input_dim = input_dim
        self.fc1 = nn.Linear(input_dim, 512)
        self.fc2 = nn.Linear(512, 256)
        self.fc3 = nn.Linear(256, 1)

    def forward(self, x):
        x = x.view(x.shape[0], -1)
        x = F.leaky_relu(self.fc1(x), 0.2)
        x = F.leaky_relu(self.fc2(x), 0.2)
        return self.fc3(x)
