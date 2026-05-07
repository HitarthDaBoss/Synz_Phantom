import torch
import argparse
import os
import sys

# Add parent directory to path so we can import models
sys.path.append(os.path.abspath(os.path.join(os.path.dirname(__file__), '../../')))

from qgan_factory.models.phantom_generator import PQWGAN_CC_Phantom
from qgan_factory.models.classical_ablation import Classical_CC_Phantom
from qgan_factory.models.qhead import PhantomQHead
from qgan_factory.data.synthesize_baseline import generate_dummy_data

def validate_checkpoint(checkpoint_path, n_samples=1000, classical=False):
    device = torch.device('cuda' if torch.cuda.is_available() else 'cpu')
    print(f"Validating on device: {device}")
    
    # Initialize
    data_dim = 384
    label_dim = 16
    z_dim = 16
    
    gen_input_dim = z_dim + label_dim
    critic_input_dim = data_dim + label_dim
    
    if classical:
        gan = Classical_CC_Phantom(
            input_dim_g=gen_input_dim, output_dim=data_dim, input_dim_d=critic_input_dim,
            hidden_features=6, hidden_layers=2, network_dim=256, cpu_dim=128
        )
    else:
        gan = PQWGAN_CC_Phantom(
            input_dim_g=gen_input_dim, output_dim=data_dim, input_dim_d=critic_input_dim,
            hidden_features=6, hidden_layers=2, spectrum_layer=2, use_noise=0.0,
            network_dim=256, cpu_dim=128
        )
        
    generator = gan.generator.to(device)
    q_head = PhantomQHead(data_dim=data_dim).to(device)
    
    ckpt = torch.load(checkpoint_path, map_location=device)
    generator.load_state_dict(ckpt['generator'])
    q_head.load_state_dict(ckpt['q_head'])
    
    generator.eval()
    q_head.eval()
    
    print("Generating reference labels...")
    _, labels = generate_dummy_data(n_samples=n_samples, data_dim=data_dim, label_dim=label_dim)
    labels = labels.to(device)
    
    print("Generating synthetic telemetry...")
    with torch.no_grad():
        z = torch.randn(n_samples, z_dim).to(device)
        gen_input = torch.cat([z, labels], dim=1)
        fake_data = generator(gen_input)
        
        # Predict labels using QHead
        proto_s, anom_s, _, _ = q_head(fake_data)
        pred_logits = torch.cat([proto_s, anom_s], dim=1)
        pred_probs = torch.sigmoid(pred_logits)
        pred_labels = (pred_probs > 0.5).float()
        
    # Calculate accuracy
    correct_slots = (pred_labels == labels).float().sum()
    total_slots = n_samples * label_dim
    accuracy = correct_slots / total_slots
    
    print(f"Validation Accuracy (Slot Matching): {accuracy.item():.4%}")
    print(f"Validation complete.")

if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument('--checkpoint', type=str, default='results_phantom/checkpoint_0.pt')
    parser.add_argument('--n_samples', type=int, default=1000)
    parser.add_argument('--classical', action='store_true')
    args = parser.parse_args()
    
    validate_checkpoint(args.checkpoint, args.n_samples, args.classical)
