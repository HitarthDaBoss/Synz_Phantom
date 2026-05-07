"""
Export the trained Critic to a PyTorch checkpoint for the Compression Engine.

Usage:
  python -m qgan_factory.export_discriminator --checkpoint results_phantom/checkpoint_500.pt

This extracts just the critic weights — the Generator and its quantum
circuits stay in Python. Only the Critic gets compressed and deployed.
"""

import argparse
import torch


def main():
    parser = argparse.ArgumentParser(description="Export trained Critic for compression")
    parser.add_argument("--checkpoint", type=str, required=True, help="Path to training checkpoint")
    parser.add_argument("--output", type=str, default="critic_export.pt", help="Output path")
    args = parser.parse_args()

    print(f"Loading checkpoint from {args.checkpoint}...")
    ckpt = torch.load(args.checkpoint, map_location="cpu")

    critic_state = ckpt["critic"]
    q_head_state = ckpt["q_head"]
    epoch = ckpt["epoch"]

    export = {
        "critic": critic_state,
        "q_head": q_head_state,
        "epoch": epoch,
        "input_dim": 400,  # data_dim(384) + label_dim(16)
        "architecture": "ClassicalCritic(400 -> 512 -> 256 -> 1)",
    }

    torch.save(export, args.output)
    print(f"Exported Critic weights (epoch {epoch}) to {args.output}")
    print(f"Architecture: {export['architecture']}")
    print(f"Keys: {list(critic_state.keys())}")

    # Print parameter counts
    n_params = sum(v.numel() for v in critic_state.values())
    print(f"Total Critic parameters: {n_params:,}")


if __name__ == "__main__":
    main()
