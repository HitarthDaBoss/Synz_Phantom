"""
Synz Phantom — QGAN Model Factory CLI

Usage:
  python -m qgan_factory.train --dummy --n_epochs 5
      Quick test with synthetic data

  python -m qgan_factory.train --master
      Train on the full aggregated dataset (CICIDS2017 + CIC-IDS2018 + UNSW-NB15)
      Shard manifest must exist at: qgan_factory/data/synz_master_dataset.pt
      Run aggregator first: python -m qgan_factory.data.aggregator

  python -m qgan_factory.train --dataset_path path/to.csv
      Train on a single CICIDS2017/UNSW-NB15 CSV

  python -m qgan_factory.train --classical --master --n_epochs 200
      Classical ablation run on the full dataset
"""

import os
import argparse

from .training.wgan_gp import train


def main():
    parser = argparse.ArgumentParser(
        description="Synz Phantom QGAN — Split-Head quantum generator training"
    )

    # Data
    parser.add_argument(
        "--dataset_path", type=str, default="datasets/cicids2017.csv",
        help="Path to a single CICIDS2017 / UNSW-NB15 CSV dataset",
    )
    parser.add_argument(
        "--master", action="store_true",
        help="Train on the full aggregated master dataset (CICIDS2017+CIC-IDS2018+UNSW-NB15). "
             "Manifest must exist at qgan_factory/data/synz_master_dataset.pt. "
             "Run aggregator first if missing.",
    )
    parser.add_argument(
        "--master_path", type=str, default="qgan_factory/data/synz_master_dataset.pt",
        help="Path to the shard manifest file (default: qgan_factory/data/synz_master_dataset.pt)",
    )
    parser.add_argument(
        "--dummy", action="store_true",
        help="Use dummy synthetic data for pipeline testing",
    )
    parser.add_argument(
        "--n_samples", type=int, default=2000,
        help="Number of dummy samples to generate (only used with --dummy)",
    )

    # Training
    parser.add_argument("--n_epochs", type=int, default=500)
    parser.add_argument("--batch_size", type=int, default=32)
    parser.add_argument("--z_dim", type=int, default=16)

    # Architecture
    parser.add_argument(
        "--hidden_features", type=int, default=6,
        help="Hidden dimension = number of qubits (6 = crystal default)",
    )
    parser.add_argument("--hidden_layers", type=int, default=2)
    parser.add_argument("--spectrum_layer", type=int, default=2)
    parser.add_argument("--use_noise", type=float, default=0.0)
    parser.add_argument(
        "--classical", action="store_true",
        help="Run classical ablation (no quantum circuits)",
    )

    # Optimizer
    parser.add_argument("--lr_g", type=float, default=0.000025)
    parser.add_argument("--lr_d", type=float, default=0.00005)

    # Network MSE
    parser.add_argument(
        "--lambda_network", type=float, default=5.0,
        help="Network structure MSE loss weight. Set 0 to disable.",
    )

    # Plateau detection
    parser.add_argument("--plateau_window", type=int, default=30)
    parser.add_argument("--plateau_tol", type=float, default=0.02)

    # Output
    parser.add_argument("--out_folder", type=str, default="./results_phantom")
    parser.add_argument("--save_interval", type=int, default=10)
    parser.add_argument("--resume_checkpoint", type=str, default="")

    args = parser.parse_args()
    os.makedirs(args.out_folder, exist_ok=True)
    train(args)


if __name__ == "__main__":
    main()
