import argparse
import yaml
import os
import torch
import sys

# Add parent directory to path so we can import compression modules
sys.path.append(os.path.abspath(os.path.join(os.path.dirname(__file__), '../')))
from compress.extract_weights import load_critic
from compress.tt_decompose import CompressedCritic, copy_weights_to_compressed, count_parameters
from compress.validate_accuracy import validate_compression

def run_sweep(critic_path, data_loader, device='cpu'):
    """
    Run a sweep over various TT ranks to find the optimal trade-off
    between size and accuracy.
    """
    orig_critic = load_critic(critic_path)
    orig_params = count_parameters(orig_critic)
    
    print(f"Original Parameters: {orig_params}")
    
    # Define rank combinations to test (fc1_rank, fc2_rank)
    rank_configs = [
        (16, 16),
        (12, 12),
        (8, 8),
        (4, 4),
        (2, 2)
    ]
    
    results = []
    
    for r1, r2 in rank_configs:
        comp_critic = CompressedCritic(400, rank_fc1=r1, rank_fc2=r2)
        copy_weights_to_compressed(orig_critic, comp_critic)
        
        comp_params = count_parameters(comp_critic)
        ratio = 1.0 - (comp_params / orig_params)
        
        avg_mse, corr = validate_compression(orig_critic, comp_critic, data_loader, device)
        
        res = {
            'rank_fc1': r1,
            'rank_fc2': r2,
            'params': comp_params,
            'compression_ratio': ratio,
            'mse': avg_mse,
            'correlation': corr
        }
        results.append(res)
        
        print(f"Ranks ({r1}, {r2}) -> Params: {comp_params} ({ratio:.1%} reduction) | MSE: {avg_mse:.6f} | Corr: {corr:.4f}")
        
    return results

if __name__ == "__main__":
    print("Sweep functionality ready. Hook this up with a real data_loader to run.")
