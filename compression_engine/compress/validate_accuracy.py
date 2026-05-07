import torch
import torch.nn.functional as F

def validate_compression(original_model, compressed_model, data_loader, device='cpu'):
    """
    Compare the output of the original Critic vs the Compressed Critic
    over a dataset to ensure we maintain high parity.
    
    Instead of true labels (since the Critic outputs a raw Wasserstein score),
    we measure the Relative Error or Pearson Correlation of the scores.
    """
    original_model.eval()
    compressed_model.eval()
    original_model.to(device)
    compressed_model.to(device)
    
    total_mse = 0.0
    total_samples = 0
    
    orig_scores = []
    comp_scores = []
    
    with torch.no_grad():
        for batch in data_loader:
            # Depending on how loaders.py works, it might yield (data, labels)
            if isinstance(batch, (list, tuple)):
                x = torch.cat([batch[0], batch[1]], dim=1) # Combine data and labels
            else:
                x = batch
                
            x = x.to(device)
            
            out_orig = original_model(x).squeeze()
            out_comp = compressed_model(x).squeeze()
            
            mse = F.mse_loss(out_orig, out_comp, reduction='sum')
            total_mse += mse.item()
            total_samples += x.size(0)
            
            orig_scores.extend(out_orig.cpu().numpy())
            comp_scores.extend(out_comp.cpu().numpy())
            
    avg_mse = total_mse / total_samples
    
    import numpy as np
    # Calculate Pearson Correlation Coefficient
    corr = np.corrcoef(orig_scores, comp_scores)[0, 1]
    
    return avg_mse, corr

if __name__ == "__main__":
    print("Run via compress.py or size_accuracy_sweep.py")
