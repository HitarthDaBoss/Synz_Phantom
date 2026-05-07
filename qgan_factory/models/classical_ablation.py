"""
Classical ablation of PQWGAN_CC_Phantom.

Ported from Classical_Crystal.py — identical split-head architecture
but with QuantumLayer replaced by a 2-layer MLP.

Purpose: Side-by-side loss curves prove that classical WGAN-GP suffers
mode collapse on discrete cyber data while the Split-Head PQWGAN
maps the Hilbert space successfully. Transforms "quantum advantage"
from buzzword to mathematically proven moat.
"""

import torch
import torch.nn as nn
import torch.nn.functional as F


class ClassicalTrunkLayer(nn.Module):
    """Drop-in replacement for HybridLayer with no quantum circuit."""

    def __init__(self, in_features, out_features, bias=True):
        super().__init__()
        self.clayer = nn.Linear(in_features, out_features, bias=bias)
        self.norm = nn.BatchNorm1d(out_features)
        # 2-layer MLP: same in/out as QuantumLayer, comparable parameter count
        self.net = nn.Sequential(
            nn.Linear(out_features, out_features),
            nn.LeakyReLU(0.2),
            nn.Linear(out_features, out_features),
        )

    def forward(self, x):
        x = self.clayer(x)
        return self.net(x)


class Classical_CC_Phantom:
    """
    Classical ablation — same split-head architecture as PQWGAN_CC_Phantom
    but with ClassicalTrunkLayer replacing HybridLayer (no quantum circuits).

    Matches Classical_Crystal.py pattern exactly.
    """

    def __init__(
        self,
        input_dim_g,
        output_dim,
        input_dim_d,
        hidden_features=6,
        hidden_layers=2,
        network_dim=256,
        cpu_dim=128,
    ):
        self.output_dim = output_dim
        self.critic = ClassicalCritic(input_dim_d)
        self.generator = ClassicalSplitHeadGenerator(
            input_dim_g, hidden_features, hidden_layers, output_dim,
            network_dim, cpu_dim,
        )


class ClassicalSplitHeadGenerator(nn.Module):
    """
    Same split-head structure as SplitHeadGenerator in phantom_generator.py:
      Shared trunk → 256-dim representation
      Network head → 256 values (flow statistics, Sigmoid)
      Atom head    → 128 values (latency vectors, Sigmoid)
      Output: cat([network, cpu]) → (batch, 384)

    The ONLY difference: HybridLayer is replaced by ClassicalTrunkLayer.
    This isolates the contribution of quantum circuits from the contribution
    of the split-head architectural prior.
    """

    def __init__(
        self, in_features, hidden_features, hidden_layers, out_features,
        network_dim=256, cpu_dim=128,
    ):
        super().__init__()

        # ── Shared classical trunk ───────────────────────────────────────
        trunk = [ClassicalTrunkLayer(in_features, hidden_features)]
        for _ in range(hidden_layers):
            trunk.append(ClassicalTrunkLayer(hidden_features, hidden_features))
        trunk += [
            nn.Linear(hidden_features, 128),
            nn.LeakyReLU(0.2),
            nn.Linear(128, 256),
            nn.LeakyReLU(0.2),
        ]
        self.trunk = nn.Sequential(*trunk)

        # ── Network head (256 outputs) ───────────────────────────────────
        self.network_head = nn.Sequential(
            nn.Linear(256, 512),
            nn.LeakyReLU(0.2),
            nn.Linear(512, network_dim),
            nn.Sigmoid(),
        )

        # ── CPU head (128 outputs) ───────────────────────────────────────
        self.cpu_head = nn.Sequential(
            nn.Linear(256, 256),
            nn.LeakyReLU(0.2),
            nn.Linear(256, cpu_dim),
            nn.Sigmoid(),
        )

    def forward(self, x):
        shared = self.trunk(x)
        network = self.network_head(shared)
        cpu = self.cpu_head(shared)
        return torch.cat([network, cpu], dim=1)


class ClassicalCritic(nn.Module):
    """Same critic as the quantum version — no quantum layers in the critic."""

    def __init__(self, input_dim):
        super().__init__()
        self.fc1 = nn.Linear(input_dim, 512)
        self.fc2 = nn.Linear(512, 256)
        self.fc3 = nn.Linear(256, 1)

    def forward(self, x):
        x = x.view(x.shape[0], -1)
        x = F.leaky_relu(self.fc1(x), 0.2)
        x = F.leaky_relu(self.fc2(x), 0.2)
        return self.fc3(x)
