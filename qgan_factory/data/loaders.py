"""
Data loaders for CICIDS2017 / UNSW-NB15 datasets.

These public datasets provide pre-tabulated CSVs with flow features.
No raw PCAP parsing needed.
"""

import os
import torch
import numpy as np
import pandas as pd
from sklearn.preprocessing import MinMaxScaler


def load_cicids_dataset(dataset_path, data_dim=384, label_dim=16):
    """
    Load CICIDS2017 or UNSW-NB15 CSV dataset.

    Expects a CSV with numeric flow features and a label column.
    Features are MinMax scaled to [0, 1] (Sigmoid output range).
    Labels are mapped to the 16-dim binary slot vector.

    Args:
        dataset_path: Path to CSV file
        data_dim: Expected data dimension (384)
        label_dim: Expected label dimension (16)

    Returns:
        data: FloatTensor of shape (n_samples, data_dim)
        labels: FloatTensor of shape (n_samples, label_dim)
    """
    print(f"Loading dataset from {dataset_path}...")
    df = pd.read_csv(dataset_path)

    # Drop NaNs and infinities
    initial_len = len(df)
    df.replace([np.inf, -np.inf], np.nan, inplace=True)
    df.dropna(inplace=True)
    if len(df) < initial_len:
        print(f"Dropped {initial_len - len(df)} rows containing NaN/Inf values.")

    # Detect label column (common names across datasets)
    label_col = None
    for candidate in ["Label", "label", "Attack", "attack_cat", "class"]:
        if candidate in df.columns:
            label_col = candidate
            break

    if label_col is None:
        raise ValueError(
            f"Could not find label column. Available columns: {list(df.columns)}"
        )

    # Extract numeric features
    feature_df = df.select_dtypes(include=[np.number]).copy()
    if label_col in feature_df.columns:
        feature_df.drop(columns=[label_col], inplace=True)

    # Pad or truncate features to match data_dim
    n_features = feature_df.shape[1]
    if n_features < data_dim:
        # Pad with zeros
        padding = pd.DataFrame(
            np.zeros((len(feature_df), data_dim - n_features)),
            columns=[f"pad_{i}" for i in range(data_dim - n_features)],
            index=feature_df.index,
        )
        feature_df = pd.concat([feature_df, padding], axis=1)
    elif n_features > data_dim:
        # Truncate to first data_dim features
        feature_df = feature_df.iloc[:, :data_dim]

    # Scale to [0, 1]
    scaler = MinMaxScaler()
    scaled_data = scaler.fit_transform(feature_df).astype(np.float32)

    # Build 16-dim binary label vectors
    # Map dataset labels to protocol + anomaly slots
    raw_labels = df[label_col].values
    labels = _map_labels_to_slots(raw_labels)

    print(f"Loaded {len(scaled_data)} samples: data={scaled_data.shape}, labels={labels.shape}")
    return torch.from_numpy(scaled_data), torch.from_numpy(labels)


def _map_labels_to_slots(raw_labels):
    """
    Map dataset string labels to 16-dim binary slot vectors.

    Protocol slots [0:8]: TCP, UDP, ICMP, DNS, HTTP, HTTPS, SSH, Modbus
    Anomaly slots [8:16]: BufferOverflow, SQLi, DMA, MemLeak, ROP, PrivEsc, DoS, PortScan

    CICIDS2017 attack labels → anomaly slots:
      "BENIGN" → all anomaly slots = 0
      "DoS*"   → slot 14 (DoS)
      "PortScan" → slot 15 (PortScan)
      "SQL Injection" → slot 9 (SQLi)
      "Brute Force*" → slot 13 (PrivEsc)
      "Infiltration" → slot 12 (ROP Chain as proxy)
      "Bot" → slot 11 (MemLeak as proxy)
      "Web Attack*" → slot 9 (SQLi)
      Other → slot 8 (BufferOverflow as catch-all)
    """
    n = len(raw_labels)
    labels = np.zeros((n, 16), dtype=np.float32)

    # Default: TCP protocol active (most traffic is TCP)
    labels[:, 0] = 1.0

    anomaly_map = {
        "dos": 14,
        "ddos": 14,
        "portscan": 15,
        "port scan": 15,
        "sql": 9,
        "web attack": 9,
        "brute force": 13,
        "ssh": 13,
        "ftp": 13,
        "infiltration": 12,
        "bot": 11,
        "heartbleed": 8,
    }

    for i, label in enumerate(raw_labels):
        label_lower = str(label).lower().strip()

        if label_lower in ("benign", "normal", "0"):
            continue  # all anomaly slots stay 0

        # Try to match known attack patterns
        matched = False
        for pattern, slot_idx in anomaly_map.items():
            if pattern in label_lower:
                labels[i, slot_idx] = 1.0
                matched = True
                break

        if not matched:
            # Unknown attack → BufferOverflow catch-all
            labels[i, 8] = 1.0

    return labels

def load_master_dataset(dataset_path="qgan_factory/data/synz_master_dataset.pt"):
    """
    Loads the aggregated master dataset from a manifest + shard files produced
    by the multi-dataset aggregator.

    Supports both:
    - Legacy single-tensor format: {'data': ..., 'labels': ...}
    - New shard manifest format:   {'shards': [...], 'stats': ...}

    Args:
        dataset_path: Path to the manifest .pt file
    Returns:
        data: FloatTensor of shape (n_samples, 384)
        labels: FloatTensor of shape (n_samples, 16)
    """
    print(f"Loading aggregated master dataset from {dataset_path}...")
    if not os.path.exists(dataset_path):
        raise FileNotFoundError(
            f"Master dataset not found at {dataset_path}. "
            f"Please run: python -m qgan_factory.data.aggregator"
        )

    manifest = torch.load(dataset_path, weights_only=False)

    # Legacy format
    if "data" in manifest:
        print(f"Master dataset loaded: {len(manifest['data']):,} samples.")
        return manifest["data"], manifest["labels"]

    # Shard format — concatenate lazily
    shard_paths = manifest["shards"]
    all_data, all_labels = [], []
    for shard_path in shard_paths:
        if not os.path.exists(shard_path):
            print(f"  [WARN] Shard not found, skipping: {shard_path}")
            continue
        shard = torch.load(shard_path, weights_only=False)
        all_data.append(shard["data"])
        all_labels.append(shard["labels"])
        print(f"  Loaded shard: {os.path.basename(shard_path)} ({len(shard['data']):,} rows)")

    if not all_data:
        raise RuntimeError("No shard files could be loaded.")

    data   = torch.cat(all_data,   dim=0)
    labels = torch.cat(all_labels, dim=0)
    print(f"Master dataset fully loaded: {len(data):,} samples.")
    return data, labels

