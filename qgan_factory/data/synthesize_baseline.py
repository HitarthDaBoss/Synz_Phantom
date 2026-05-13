"""
Dummy synthetic data generator for Synz Phantom.

Generates random data in the correct shape for pipeline testing
before real CICIDS2017/UNSW-NB15 data is loaded.
Same pattern as AquaLock's dummy SWaT generator.
"""

import torch
import numpy as np


def generate_dummy_data(n_samples=2000, data_dim=384, label_dim=16):
    """
    Generate random synthetic data for pipeline testing.

    Args:
        n_samples: Number of samples to generate
        data_dim: Data vector dimension (256 network + 128 cpu = 384)
        label_dim: Label vector dimension (8 protocol + 8 anomaly = 16)

    Returns:
        data: FloatTensor of shape (n_samples, data_dim) in [0, 1]
        labels: FloatTensor of shape (n_samples, label_dim) binary slots
    """
    np.random.seed(42)

    # Generate data in [0, 1] — Sigmoid output range
    data = np.random.rand(n_samples, data_dim).astype(np.float32)

    # Generate binary slot labels matching real training distribution
    labels = np.zeros((n_samples, label_dim), dtype=np.float32)
    for i in range(n_samples):
        # aggregator.py currently defaults all protocols to TCP (slot 0)
        labels[i, 0] = 1.0

        # Each sample has at most 1 active anomaly slot (since aggregator breaks on first match)
        if np.random.rand() > 0.5:  # 50% normal, 50% anomalous
            anom_idx = np.random.choice(8)
            labels[i, 8 + anom_idx] = 1.0

    print(f"Generated {n_samples} dummy samples: data={data.shape}, labels={labels.shape}")
    return torch.from_numpy(data), torch.from_numpy(labels)
