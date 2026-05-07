"""
PhantomQHead — InfoGAN-style auxiliary classifier for Synz Phantom.

Adapted from QHead in QINR-QGAN-Crystal/train_crystal.py.

Crystal version:
  Slot predictions: mg_slot(8) + mn_slot(8) + o_slot(12) = 28 binary logits
  Count predictions: mg_count(9) + mn_count(9) + o_count(13) = 31 classes

Phantom version — 16-dim binary slot vector:
  Protocol Slots (8): TCP, UDP, ICMP, DNS, HTTP, HTTPS, SSH, Modbus
    → Binary occupancy per protocol (BCE loss)
    → Including Modbus directly supports OT/hardware wedge strategy

  Anomaly Slots (8): Buffer Overflow, SQL Injection, DMA Latency Spike,
    Memory Leak, ROP Chain, Privilege Escalation, DoS, Port Scan
    → Binary occupancy per threat primitive (BCE loss)

  Count predictions (2 groups):
    protocol_count: sum of protocol slots (0..8 classes, CE loss)
    anomaly_count: sum of anomaly slots (0..8 classes, CE loss)

The Critic forces the Generator to output tensors that trigger
specific combinations of these 16 slots — not random noise.
"""

import torch
import torch.nn as nn


# Slot names for reference / logging
PROTOCOL_NAMES = ["TCP", "UDP", "ICMP", "DNS", "HTTP", "HTTPS", "SSH", "Modbus"]
ANOMALY_NAMES = [
    "BufferOverflow",
    "SQLInjection",
    "DMALatencySpike",
    "MemoryLeak",
    "ROPChain",
    "PrivilegeEscalation",
    "DoS",
    "PortScan",
]


class PhantomQHead(nn.Module):
    """
    Auxiliary classifier attached to the Critic.

    Input  : raw data vector (384-dim = 256 network + 128 cpu).
    Outputs:
      Protocol slot predictions — 8 binary logits (BCE)
      Anomaly slot predictions  — 8 binary logits (BCE)
      Protocol count            — 9 logits (n_protocols ∈ {0…8}, CE)
      Anomaly count             — 9 logits (n_anomalies ∈ {0…8}, CE)
    """

    PROTOCOL_SLOTS = 8
    ANOMALY_SLOTS = 8
    PROTOCOL_CLASSES = 9  # count 0..8
    ANOMALY_CLASSES = 9  # count 0..8

    def __init__(self, data_dim=384):
        super().__init__()
        hidden = 256
        self.shared = nn.Sequential(
            nn.Linear(data_dim, hidden),
            nn.LeakyReLU(0.2),
            nn.Linear(hidden, hidden),
            nn.LeakyReLU(0.2),
        )
        # Slot branches (binary occupancy)
        self.protocol_slot = nn.Linear(hidden, self.PROTOCOL_SLOTS)
        self.anomaly_slot = nn.Linear(hidden, self.ANOMALY_SLOTS)
        # Count branches (multi-class)
        self.protocol_count = nn.Linear(hidden, self.PROTOCOL_CLASSES)
        self.anomaly_count = nn.Linear(hidden, self.ANOMALY_CLASSES)

    def forward(self, x):
        h = self.shared(x)
        return (
            self.protocol_slot(h),
            self.anomaly_slot(h),
            self.protocol_count(h),
            self.anomaly_count(h),
        )

    @staticmethod
    def _count_targets(labels_16):
        """Derive integer count targets from 16-dim binary slot labels."""
        n_protocol = labels_16[:, 0:8].sum(dim=1).long().clamp(0, 8)
        n_anomaly = labels_16[:, 8:16].sum(dim=1).long().clamp(0, 8)
        return n_protocol, n_anomaly

    def q_real_loss(self, data, labels_16):
        """
        Q-Head loss on REAL data.

        L_Q_real = BCE_slot(protocol) + BCE_slot(anomaly)
                 + 0.3 * [CE_count(protocol) + CE_count(anomaly)]

        Used inside Critic loss:
          L_D = L_critic + λ_gp * GP + 0.001 * L_Q_real

        Matches the crystal QHead pattern where the coefficient (0.001)
        keeps the BCE+CE magnitude comparable to the Wasserstein term.
        """
        proto_s, anom_s, proto_c, anom_c = self.forward(data)
        bce = nn.BCEWithLogitsLoss()
        ce = nn.CrossEntropyLoss()
        n_proto, n_anom = self._count_targets(labels_16)

        slot_loss = bce(proto_s, labels_16[:, 0:8]) + bce(
            anom_s, labels_16[:, 8:16]
        )
        count_loss = ce(proto_c, n_proto) + ce(anom_c, n_anom)
        return slot_loss + 0.3 * count_loss

    def q_fake_loss(self, data, labels_16):
        """
        Q-Head loss on FAKE (generated) data.

        L_Q_fake = 0.01 * [CE_count(protocol) + CE_count(anomaly)]

        Used inside Generator loss:
          L_G = -E[D(G(z))] + L_Q_fake + cell_w * L_network

        Penalises the Generator if the Q-Head cannot recover the correct
        composition from the generated telemetry — same pattern as crystal.
        """
        _, _, proto_c, anom_c = self.forward(data)
        ce = nn.CrossEntropyLoss()
        n_proto, n_anom = self._count_targets(labels_16)
        return 0.01 * (ce(proto_c, n_proto) + ce(anom_c, n_anom))
