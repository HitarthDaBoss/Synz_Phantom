import torch
import os
import sys

# Add qgan_factory to path so we can import ClassicalCritic if needed
sys.path.append(os.path.abspath(os.path.join(os.path.dirname(__file__), '../../')))
from qgan_factory.models.phantom_generator import ClassicalCritic

def load_critic(checkpoint_path, input_dim=400):
    """
    Load the trained ClassicalCritic from a checkpoint.
    """
    if not os.path.exists(checkpoint_path):
        raise FileNotFoundError(f"Checkpoint not found at {checkpoint_path}")
    
    # Load the state dict
    state_dict = torch.load(checkpoint_path, map_location='cpu')
    
    # Check if the state dict has a 'critic_state_dict' key (if saved as a full dict)
    if 'critic_state_dict' in state_dict:
        state_dict = state_dict['critic_state_dict']
        
    critic = ClassicalCritic(input_dim=input_dim)
    if 'critic' in state_dict:
        state_dict = state_dict['critic']
    
    critic.load_state_dict(state_dict)
    critic.eval()
    return critic

def extract_linear_weights(critic):
    """
    Extract weights and biases from the Critic's nn.Linear layers.
    Returns a dictionary of names to (weight, bias) tuples.
    """
    layers = {}
    for name, module in critic.named_modules():
        if isinstance(module, torch.nn.Linear):
            layers[name] = (module.weight.data, module.bias.data)
    return layers

if __name__ == "__main__":
    # Test with a dummy model
    dummy_critic = ClassicalCritic(400)
    weights = extract_linear_weights(dummy_critic)
    for name, (w, b) in weights.items():
        print(f"Layer: {name}, Weight shape: {w.shape}, Bias shape: {b.shape}")
