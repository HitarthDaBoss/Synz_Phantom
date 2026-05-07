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

    # Generate binary slot labels (sparse — most slots off)
    labels = np.zeros((n_samples, label_dim), dtype=np.float32)
    for i in range(n_samples):
        # Each sample has 1-3 active protocol slots
        n_proto = np.random.randint(1, 4)
        proto_idx = np.random.choice(8, n_proto, replace=False)
        labels[i, proto_idx] = 1.0

        # Each sample has 0-2 active anomaly slots
        n_anom = np.random.randint(0, 3)
        if n_anom > 0:
            anom_idx = np.random.choice(8, n_anom, replace=False)
            labels[i, 8 + anom_idx] = 1.0

    print(f"Generated {n_samples} dummy samples: data={data.shape}, labels={labels.shape}")
    return torch.from_numpy(data), torch.from_numpy(labels)
