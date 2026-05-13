"""
Synz Phantom - Multi-Dataset Aggregation & Processing Pipeline
==============================================================
Ingests CICIDS2017, CSE-CIC-IDS2018, and UNSW-NB15 from raw CSVs,
harmonizes them into a unified 384-dim feature space with 16-dim AC-WGAN
labels, and saves the master dataset as a .pt file.

Usage:
    python -m qgan_factory.data.aggregator
    python -m qgan_factory.data.aggregator --raw_dir qgan_factory/data/raw --out_file qgan_factory/data/synz_master_dataset.pt --chunk_size 100000
"""

import os
import glob
import argparse
import time
import torch
import numpy as np
import pandas as pd # type: ignore
from sklearn.preprocessing import MinMaxScaler # type: ignore
from typing import Any

# ─────────────────────────────────────────────
# Dataset-Specific Configuration
# ─────────────────────────────────────────────

# Columns to drop from specific datasets (non-numeric, ID, or timestamp fields)
DROP_COLUMNS_BY_DATASET = {
    "cicids2017": [],               # All 79 columns are numeric flow features
    "cicids2018": [                 # CSE-CIC-IDS2018 has some extra string fields
        "Timestamp",
        "Src IP", "Dst IP",
        "src_ip", "dst_ip",
    ],
    "unswnb15": [                   # UNSW-NB15 has IP, service, state as strings
        "srcip", "dstip",
        "proto", "state", "service",
        "attack_cat",               # String label (handled separately)
        "Stime", "Ltime",           # Unix timestamps — strip
    ],
}

# Label column names per dataset
LABEL_COLS_BY_DATASET = {
    "cicids2017": ["Label"],
    "cicids2018": ["Label"],
    "unswnb15":   ["attack_cat", "Label"],   # prefer attack_cat, fallback to binary Label

}

# UNSW-NB15 raw CSVs have no header row — apply these column names explicitly
UNSW_NB15_COLUMNS = [
    'srcip', 'sport', 'dstip', 'dsport', 'proto', 'state', 'dur',
    'sbytes', 'dbytes', 'sttl', 'dttl', 'sloss', 'dloss', 'service',
    'Sload', 'Dload', 'Spkts', 'Dpkts', 'swin', 'dwin', 'stcpb', 'dtcpb',
    'smeansz', 'dmeansz', 'trans_depth', 'res_bdy_len', 'Sjit', 'Djit',
    'Stime', 'Ltime', 'Sintpkt', 'Dintpkt', 'tcprtt', 'synack', 'ackdat',
    'is_sm_ips_ports', 'ct_state_ttl', 'ct_flw_http_mthd', 'is_ftp_login',
    'ct_ftp_cmd', 'ct_srv_src', 'ct_srv_dst', 'ct_dst_ltm', 'ct_src_ltm',
    'ct_src_dport_ltm', 'ct_dst_sport_ltm', 'ct_dst_src_ltm',
    'attack_cat', 'Label',
]


# ─────────────────────────────────────────────
# Label Mapping (unified 16-dim slot vector)
# ─────────────────────────────────────────────
# Protocol slots [0:8] : TCP, UDP, ICMP, DNS, HTTP, HTTPS, SSH, Modbus
# Anomaly slots  [8:16]: BufferOverflow, SQLi, DMA, MemLeak, ROP, PrivEsc, DoS, PortScan

ANOMALY_MAP = {
    # DoS / DDoS
    "dos":              14,
    "ddos":             14,
    "hulk":             14,
    "goldeneye":        14,
    "slowloris":        14,
    "slowhttptest":     14,
    "loic":             14,
    "hoic":             14,
    # Port scan
    "portscan":         15,
    "port scan":        15,
    "masscan":          15,
    "nmap":             15,
    # SQL / Web
    "sql":              9,
    "web attack":       9,
    "xss":              9,
    # Brute force / PrivEsc
    "brute force":      13,
    "brute-force":      13,
    "ftp":              13,
    "ssh":              13,
    "patator":          13,
    "password":         13,
    # Infiltration / C2
    "infiltration":     12,
    "backdoor":         12,
    "command":          12,
    # Botnet / C&C
    "bot":              11,
    "worms":            11,
    # Heartbleed / Exploits
    "heartbleed":       8,
    "exploit":          8,
    "shellcode":        8,
    "generic":          8,
    # Fuzzing (catch-all → BufferOverflow)
    "fuzz":             8,
    "reconnaissance":   15,    # recon ~= port scan
    "analysis":         15,
}

def map_labels_to_slots(raw_labels: np.ndarray, is_binary: bool = False) -> np.ndarray:
    """Map raw string/int labels → 16-dim binary slot vectors."""
    n = len(raw_labels)
    labels = np.zeros((n, 16), dtype=np.float32)
    labels[:, 0] = 1.0  # Default: TCP protocol active

    for i, label in enumerate(raw_labels):
        if is_binary:
            # UNSW-NB15 binary 'label' column: 0=normal, 1=attack
            if int(label) == 1:
                labels[i, 8] = 1.0   # generic attack catch-all
            continue

        label_lower = str(label).lower().strip()

        # Normal traffic
        if label_lower in ("benign", "normal", "0", ""):
            continue

        matched = False
        for pattern, slot in ANOMALY_MAP.items():
            if pattern in label_lower:
                labels[i, slot] = 1.0
                matched = True
                break

        if not matched:
            labels[i, 8] = 1.0  # Unknown → BufferOverflow catch-all

    return labels


# ─────────────────────────────────────────────
# Per-Dataset CSV Discovery
# ─────────────────────────────────────────────

def discover_csvs(raw_dir: str) -> dict:
    """Walk the raw directory tree, returning {dataset_name: [csv_paths]}."""
    discovered = {}

    known_dirs = {
        "cicids2017": os.path.join(raw_dir, "cicids2017"),
        "cicids2018": os.path.join(raw_dir, "cicids2018"),
        "unswnb15":   os.path.join(raw_dir, "unswnb15"),
    }

    for name, base in known_dirs.items():
        if not os.path.isdir(base):
            print(f"  [SKIP] {name} directory not found: {base}")
            continue
        csvs = glob.glob(os.path.join(base, "**", "*.csv"), recursive=True)
        # For UNSW-NB15 skip the metadata CSVs
        if name == "unswnb15":
            csvs = [c for c in csvs if "feature" not in os.path.basename(c).lower()
                    and "event" not in os.path.basename(c).lower()
                    and "training-set" not in os.path.basename(c).lower()
                    and "testing-set" not in os.path.basename(c).lower()]
        discovered[name] = sorted(csvs)
        print(f"  [{name}] Found {len(csvs)} CSV file(s).")

    return discovered


# ─────────────────────────────────────────────
# Core Processing Logic
# ─────────────────────────────────────────────

def process_dataset(name: str, csv_paths: list, data_dim: int, chunk_size: int):
    """
    Process all CSVs for a single dataset name.
    Reads in chunks to avoid OOM on large files (e.g. 4 GB CSE-CIC-IDS2018 files).

    Returns:
        data_tensor:  FloatTensor (n_samples, data_dim)
        label_tensor: FloatTensor (n_samples, 16)
    """
    drop_cols   = DROP_COLUMNS_BY_DATASET.get(name, [])
    label_pref  = LABEL_COLS_BY_DATASET.get(name, ["Label"])

    all_data   = []
    all_labels = []
    total_raw  = 0
    total_kept = 0

    for csv_path in csv_paths:
        filename = os.path.basename(csv_path)
        file_size_mb = os.path.getsize(csv_path) / 1e6
        print(f"\n  Processing [{name}] {filename} ({file_size_mb:.1f} MB)...")

        try:
            # Chunk-read to handle files up to 4 GB safely
            # UNSW-NB15 raw files have no header — inject column names
            kwargs: dict[str, Any] = dict(chunksize=chunk_size, low_memory=False,
                         encoding='latin-1', on_bad_lines='skip')
            if name == 'unswnb15':
                kwargs['header'] = None
                kwargs['names'] = UNSW_NB15_COLUMNS
            reader = pd.read_csv(csv_path, **kwargs)
        except Exception as e:
            print(f"    [ERROR] Could not open {csv_path}: {e}")
            continue

        for chunk_idx, chunk in enumerate(reader):
            # Strip whitespace from column names (CICIDS2018 has leading spaces)
            chunk.columns = chunk.columns.str.strip()

            # Drop known non-numeric / ID columns
            to_drop = [c for c in drop_cols if c in chunk.columns]
            if to_drop:
                chunk.drop(columns=to_drop, inplace=True)

            # Detect label column
            label_col = None
            is_binary = False
            for candidate in label_pref:
                if candidate in chunk.columns:
                    label_col = candidate
                    # UNSW-NB15 binary 'Label' column: 0=normal, 1=attack
                    if candidate == "Label" and name == "unswnb15":
                        is_binary = True
                    break

            if label_col is None:
                if chunk_idx == 0:
                    print(f"    [WARN] No label column found in {filename}. Columns: {list(chunk.columns)[:8]}...")
                continue

            raw_labels = chunk[label_col].values

            # Drop label column from features
            chunk.drop(columns=[label_col], inplace=True, errors='ignore')

            # Keep only numeric columns
            feature_chunk = chunk.select_dtypes(include=[np.number]).copy()

            # Clean NaN / Inf
            n_before = len(feature_chunk)
            feature_chunk.replace([np.inf, -np.inf], np.nan, inplace=True)
            mask = feature_chunk.isna().any(axis=1)
            feature_chunk = feature_chunk[~mask]
            raw_labels = raw_labels[~mask]
            n_after = len(feature_chunk)
            total_raw  += n_before
            total_kept += n_after

            if len(feature_chunk) == 0:
                continue

            # Homogenize feature dimensions → data_dim
            n_feat = feature_chunk.shape[1]
            if n_feat < data_dim:
                pad = np.zeros((len(feature_chunk), data_dim - n_feat), dtype=np.float32)
                data_arr = np.concatenate([feature_chunk.values.astype(np.float32), pad], axis=1)
            elif n_feat > data_dim:
                data_arr = feature_chunk.values[:, :data_dim].astype(np.float32)
            else:
                data_arr = feature_chunk.values.astype(np.float32)

            # MinMax scale per chunk (fast, memory-efficient)
            scaler = MinMaxScaler()
            data_arr = scaler.fit_transform(data_arr).astype(np.float32)

            # Map labels
            label_arr = map_labels_to_slots(raw_labels, is_binary=is_binary)

            all_data.append(torch.from_numpy(data_arr))
            all_labels.append(torch.from_numpy(label_arr))

            if (chunk_idx + 1) % 5 == 0:
                print(f"    ... {total_kept:,} samples processed so far.")

    print(f"\n  [{name}] Complete: {total_kept:,} / {total_raw:,} rows retained after cleaning.")

    if not all_data:
        return None, None

    return torch.cat(all_data, dim=0), torch.cat(all_labels, dim=0)


# ─────────────────────────────────────────────
# Master Aggregation Entry Point
# ─────────────────────────────────────────────

def aggregate_datasets(
    raw_dir: str   = "qgan_factory/data/raw",
    out_file: str  = "qgan_factory/data/synz_master_dataset.pt",
    data_dim: int  = 384,
    chunk_size: int = 100_000,
):
    print("=" * 65)
    print("Synz Phantom — Multi-Dataset Aggregation Pipeline")
    print("=" * 65)
    t0 = time.time()

    # 1. Discover datasets
    print("\n[1/3] Discovering CSV files...")
    datasets = discover_csvs(raw_dir)
    if not datasets:
        print("No datasets found. Exiting.")
        return False

    # 2. Process each dataset
    print("\n[2/3] Processing datasets...")
    master_data_parts   = []
    master_label_parts  = []
    dataset_stats       = {}

    for name, csvs in datasets.items():
        if not csvs:
            print(f"  [{name}] No CSVs found, skipping.")
            continue

        data, labels = process_dataset(name, csvs, data_dim, chunk_size)

        if data is None:
            print(f"  [{name}] Produced no usable data.")
            continue

        master_data_parts.append(data)
        master_label_parts.append(labels)
        dataset_stats[name] = len(data)
        print(f"  [{name}] -> {len(data):,} samples added to master.")

    if not master_data_parts:
        print("Aggregation failed: no valid data from any dataset.")
        return False

    # 3. Save per-dataset shards (avoids a ~35 GB RAM spike from a single cat)
    print("\n[3/3] Saving per-dataset shards...")
    out_dir = os.path.dirname(os.path.abspath(out_file))
    os.makedirs(out_dir, exist_ok=True)

    shard_paths = []
    total_samples = 0
    total_attack_counts = torch.zeros(8)
    total_normal = 0

    for (name, _), shard_data, shard_labels in zip(datasets.items(), master_data_parts, master_label_parts):
        # Shuffle within shard
        perm = torch.randperm(len(shard_data))
        shard_data   = shard_data[perm]
        shard_labels = shard_labels[perm]

        shard_path = os.path.join(out_dir, f"synz_shard_{name}.pt")
        torch.save({"data": shard_data, "labels": shard_labels}, shard_path)
        shard_paths.append(shard_path)
        total_samples += len(shard_data)
        total_attack_counts += shard_labels[:, 8:].sum(dim=0).float()
        total_normal += int((shard_labels[:, 8:].sum(dim=1) == 0).sum())
        print(f"  Saved shard: {shard_path}  ({len(shard_data):,} rows)")
        del shard_data, shard_labels  # Free RAM immediately

    # Save manifest
    slot_names = ["BufferOverflow", "SQLi", "DMA", "MemLeak", "ROP", "PrivEsc", "DoS", "PortScan"]
    torch.save({
        "shards":    shard_paths,
        "stats":     dataset_stats,
        "data_dim":  data_dim,
        "total_samples": total_samples,
    }, out_file)

    elapsed = time.time() - t0
    print(f"\n  Attack Slot Distribution (across all shards):")
    print(f"    BENIGN:          {total_normal:>10,}")
    for i, sname in enumerate(slot_names):
        print(f"    {sname:<18} {int(total_attack_counts[i]):>10,}")

    print(f"\n{'=' * 65}")
    print(f"Manifest saved → {out_file}")
    print(f"Total samples  : {total_samples:,}")
    print(f"Shards         : {len(shard_paths)}")
    print(f"Time elapsed   : {elapsed:.1f}s")
    print(f"{'=' * 65}")
    return True



if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Synz Phantom Data Aggregator")
    parser.add_argument("--raw_dir",    type=str, default="qgan_factory/data/raw")
    parser.add_argument("--out_file",   type=str, default="qgan_factory/data/synz_master_dataset.pt")
    parser.add_argument("--data_dim",   type=int, default=384)
    parser.add_argument("--chunk_size", type=int, default=100_000,
                        help="Rows per chunk (lower = less RAM usage for large files)")
    args = parser.parse_args()
    aggregate_datasets(args.raw_dir, args.out_file, args.data_dim, args.chunk_size)
