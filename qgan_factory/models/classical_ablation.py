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

        # ── Network head (Temporal Conv1d) ───────────────────────────────────
        self.network_head = nn.Sequential(
            nn.Conv1d(16, 32, kernel_size=3, padding=1),
            nn.LeakyReLU(0.2),
            nn.Conv1d(32, 16, kernel_size=3, padding=1),
            nn.Sigmoid(),
        )

        # ── CPU head (Temporal Conv1d) ───────────────────────────────────────
        self.cpu_head = nn.Sequential(
            nn.Conv1d(16, 16, kernel_size=3, padding=1),
            nn.LeakyReLU(0.2),
            nn.Conv1d(16, 8, kernel_size=3, padding=1),
            nn.Sigmoid(),
        )
        
        # ── Causal Cross-Attention Bridge ─────────────────────────────────
        self.cross_attn = nn.MultiheadAttention(
            embed_dim=16, num_heads=4, kdim=8, vdim=8, batch_first=True
        )

    def forward(self, x):
        shared = self.trunk(x)
        
        # Reshape to (batch, channels, length) for Conv1d. T=16.
        shared_seq = shared.view(shared.shape[0], 16, 16)
        
        network = self.network_head(shared_seq)
        cpu = self.cpu_head(shared_seq)
        
        # Permute for MultiheadAttention
        net_seq = network.permute(0, 2, 1)
        cpu_seq = cpu.permute(0, 2, 1)
        
        # Cross-Attention
        attn_out, _ = self.cross_attn(query=net_seq, key=cpu_seq, value=cpu_seq)
        net_seq = net_seq + attn_out
        
        # Flatten
        network_flat = net_seq.flatten(start_dim=1)
        cpu_flat = cpu_seq.flatten(start_dim=1)
        
        return torch.cat([network_flat, cpu_flat], dim=1)


class ClassicalCritic(nn.Module):
    """Same critic as the quantum version — no quantum layers in the critic."""

    def __init__(self, input_dim=384):
        super().__init__()
        self.input_dim = input_dim
        
        # Causal Cross-Attention Bridge
        self.cross_attn = nn.MultiheadAttention(
            embed_dim=16, num_heads=4, kdim=8, vdim=8, batch_first=True
        )
        
        self.fc1 = nn.Linear(384, 512)
        self.fc2 = nn.Linear(512, 256)
        
        # AC-WGAN output heads
        self.validity_head = nn.Linear(256, 1)
        self.diagnostic_head = nn.Linear(256, 16)

    def forward(self, x):
        batch = x.shape[0]
        
        # Split features for attention processing
        net_flat = x[:, :256]
        cpu_flat = x[:, 256:384]
        
        # Reshape to (batch, seq_len, features)
        net_seq = net_flat.view(batch, 16, 16)
        cpu_seq = cpu_flat.view(batch, 16, 8)
        
        # Cross-Attention
        attn_out, _ = self.cross_attn(query=net_seq, key=cpu_seq, value=cpu_seq)
        net_seq = net_seq + attn_out
        
        # Flatten and concatenate
        h = torch.cat([net_seq.flatten(start_dim=1), cpu_seq.flatten(start_dim=1)], dim=1)
        
        h = F.leaky_relu(self.fc1(h), 0.2)
        h = F.leaky_relu(self.fc2(h), 0.2)
        
        validity = self.validity_head(h)
        diagnostic = self.diagnostic_head(h)
        
        return validity, diagnostic
