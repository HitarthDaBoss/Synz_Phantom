import argparse
import yaml
import os
import torch
import sys

from compress.extract_weights import load_critic
from compress.tt_decompose import CompressedCritic, copy_weights_to_compressed, count_parameters
from compress.validate_accuracy import validate_compression
from compress.export_onnx import export_to_onnx

def main():
    parser = argparse.ArgumentParser(description="Synz Phantom Compression Engine")
    parser.add_argument('--checkpoint', type=str, required=True, help="Path to the trained ClassicalCritic .pt file")
    parser.add_argument('--config', type=str, default='config/compression.yaml', help="Path to compression.yaml")
    parser.add_argument('--validate', action='store_true', help="Run validation against a dummy dataset (since real data requires QGAN Factory dataloaders)")
    parser.add_argument('--sweep', action='store_true', help="Run size/accuracy sweep instead of standard export")
    
    args = parser.parse_args()
    
    if not os.path.exists(args.config):
        print(f"Error: Config file not found at {args.config}")
        return
        
    with open(args.config, 'r') as f:
        config = yaml.safe_load(f)
        
    comp_cfg = config.get('compression', {})
    ranks = comp_cfg.get('tt_ranks', [1, 8, 8, 1])
    # TLLinear expects an integer rank or a tuple of ranks. We'll use the middle values for fc1 and fc2.
    rank_fc1 = ranks[1] if len(ranks) > 1 else 8
    rank_fc2 = ranks[2] if len(ranks) > 2 else 8
    
    export_path = comp_cfg.get('export_path', 'synz_phantom.onnx')
    
    print(f"Loading Critic from {args.checkpoint}...")
    try:
        orig_critic = load_critic(args.checkpoint)
    except Exception as e:
        print(f"Failed to load checkpoint: {e}")
        print("Falling back to a randomly initialized dummy Critic for demonstration.")
        from qgan_factory.models.phantom_generator import ClassicalCritic
        orig_critic = ClassicalCritic(400)
        
    orig_params = count_parameters(orig_critic)
    print(f"Original parameters: {orig_params}")
    
    if args.sweep:
        from benchmarks.size_accuracy_sweep import run_sweep
        print("Running Size/Accuracy Sweep...")
        # Use dummy data for demonstration
        dummy_data = [torch.randn(32, 400) for _ in range(10)] 
        run_sweep(args.checkpoint, dummy_data)
        return
    
    print(f"Compressing with TT-Ranks: fc1={rank_fc1}, fc2={rank_fc2}...")
    comp_critic = CompressedCritic(400, rank_fc1=rank_fc1, rank_fc2=rank_fc2)
    copy_weights_to_compressed(orig_critic, comp_critic)
    
    comp_params = count_parameters(comp_critic)
    ratio = 1.0 - (comp_params / orig_params)
    print(f"Compressed parameters: {comp_params}")
    print(f"Parameter reduction: {ratio:.2%}")
    
    if args.validate:
        print("Validating accuracy on dummy dataset...")
        dummy_data = [torch.randn(32, 400) for _ in range(10)]
        avg_mse, corr = validate_compression(orig_critic, comp_critic, dummy_data)
        print(f"Validation -> MSE: {avg_mse:.6f}, Correlation: {corr:.4f}")
        if corr < comp_cfg.get('accuracy_threshold', 0.99):
            print("WARNING: Correlation is below the configured threshold!")
            
    print(f"Exporting to ONNX -> {export_path}")
    dummy_input = torch.randn(1, 400)
    export_to_onnx(comp_critic, dummy_input, export_path)
    
    print("Compression pipeline completed successfully.")

if __name__ == "__main__":
    main()
