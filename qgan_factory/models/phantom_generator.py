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

        # ── Network head (Temporal Conv1d) ────────────────────────────────
        # Processes F=16 channels over T=16 sequence length
        self.network_head = nn.Sequential(
            nn.Conv1d(16, 32, kernel_size=3, padding=1),
            nn.LeakyReLU(0.2),
            nn.Conv1d(32, 16, kernel_size=3, padding=1),
            nn.Sigmoid(),
        )

        # ── CPU head (Temporal Conv1d) ────────────────────────────────────
        # Processes F=16 channels into F_cpu=8 over T=16 sequence length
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

    def forward(self, coords):
        coords = coords.clone().detach().requires_grad_(True)
        shared = self.trunk(coords)  # (batch, 256)
        
        # Reshape to (batch, channels, length) for Conv1d. T=16, channels=16.
        shared_seq = shared.view(shared.shape[0], 16, 16)
        
        network = self.network_head(shared_seq)  # (batch, 16, 16)
        cpu = self.cpu_head(shared_seq)          # (batch, 8, 16)
        
        # Permute to (batch, seq_len, features) for MultiheadAttention
        net_seq = network.permute(0, 2, 1)  # (batch, 16, 16)
        cpu_seq = cpu.permute(0, 2, 1)      # (batch, 16, 8)
        
        # Cross-Attention: Query = network, Key/Value = cpu
        attn_out, _ = self.cross_attn(query=net_seq, key=cpu_seq, value=cpu_seq)
        net_seq = net_seq + attn_out  # Residual connection explicitly models causality
        
        # Flatten back to 384 dimensions
        network_flat = net_seq.flatten(start_dim=1)  # (batch, 256)
        cpu_flat = cpu_seq.flatten(start_dim=1)      # (batch, 128)
        
        return torch.cat([network_flat, cpu_flat], dim=1)  # (batch, 384)


class ClassicalCritic(nn.Module):
    """
    Classical AC-WGAN critic.

    Input: 384-dim telemetry (no external label required).
    Cross-Attention evaluates causal masking alignment between network & CPU.
    Outputs:
      - validity_head: Raw Wasserstein score
      - diagnostic_head: 16-dim categorical exploit logits
    """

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
        self.diagnostic_head = nn.Linear(256, 16)  # 8 protocol + 8 anomaly logits

    def forward(self, x):
        batch = x.shape[0]
        
        # Split features for attention processing
        net_flat = x[:, :256]
        cpu_flat = x[:, 256:384]
        
        # Reshape to (batch, seq_len, features). T=16.
        net_seq = net_flat.view(batch, 16, 16)
        cpu_seq = cpu_flat.view(batch, 16, 8)
        
        # Cross-Attention: Query = network, Key/Value = cpu
        attn_out, _ = self.cross_attn(query=net_seq, key=cpu_seq, value=cpu_seq)
        net_seq = net_seq + attn_out
        
        # Flatten and concatenate
        h = torch.cat([net_seq.flatten(start_dim=1), cpu_seq.flatten(start_dim=1)], dim=1)
        
        h = F.leaky_relu(self.fc1(h), 0.2)
        h = F.leaky_relu(self.fc2(h), 0.2)
        
        validity = self.validity_head(h)
        diagnostic = self.diagnostic_head(h)
        
        return validity, diagnostic
