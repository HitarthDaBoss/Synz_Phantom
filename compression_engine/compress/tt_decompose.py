import torch
import torch.nn as nn
import torch.nn.functional as F
import tensorly as tl
from tensorly.decomposition import tensor_train
from tltorch import FactorizedLinear

tl.set_backend('pytorch')

def compress_linear_layer(weight, bias, shape, rank):
    """
    Manually compress a linear layer's weight matrix using TensorLy TT-SVD.
    (Alternative to directly using TLLinear for deeper custom control).
    
    weight: (out_features, in_features)
    shape: The tensorized shape, e.g., for 512x400 -> ((8, 8, 8), (5, 8, 10))
    rank: The TT-ranks, e.g., [1, 8, 8, 1]
    """
    # Tensorize the weight matrix
    # Note: TensorLy TT decomposition expects a tensor of order (d1*d2*...)
    tensorized_weight = tl.reshape(weight, shape)
    
    # Perform TT-SVD
    factors = tensor_train(tensorized_weight, rank=rank)
    return factors

class CompressedCritic(nn.Module):
    """
    A drop-in replacement for ClassicalCritic that uses tensor-train
    decomposed linear layers to save parameters.
    """
    def __init__(self, input_dim=400, rank_fc1=8, rank_fc2=8):
        super().__init__()
        self.input_dim = input_dim
        
        # fc1: 400 -> 512
        # Tensorize: 400 = 8 * 5 * 10
        #            512 = 8 * 8 * 8
        self.fc1 = FactorizedLinear(
            in_tensorized_features=(8, 5, 10), 
            out_tensorized_features=(8, 8, 8), 
            bias=True, 
            factorization='blocktt',
            rank=rank_fc1
        )
        
        # fc2: 512 -> 256
        # Tensorize: 512 = 8 * 8 * 8
        #            256 = 4 * 8 * 8
        self.fc2 = FactorizedLinear(
            in_tensorized_features=(8, 8, 8), 
            out_tensorized_features=(4, 8, 8), 
            bias=True, 
            factorization='blocktt',
            rank=rank_fc2
        )
        
        # fc3: 256 -> 1 (Usually not worth compressing, so keep as standard Linear)
        self.fc3 = nn.Linear(256, 1)

    def forward(self, x):
        x = x.view(x.shape[0], -1)
        x = F.leaky_relu(self.fc1(x), 0.2)
        x = F.leaky_relu(self.fc2(x), 0.2)
        return self.fc3(x)

def copy_weights_to_compressed(original_critic, compressed_critic):
    """
    A helper to directly decompose and load weights into the TLLinear modules
    from the original linear modules.
    TLLinear.factorize() handles the TT-SVD internally.
    """
    with torch.no_grad():
        # Use from_linear to instantiate a new factorized linear initialized from the original
        compressed_critic.fc1 = FactorizedLinear.from_linear(
            original_critic.fc1, 
            rank=compressed_critic.fc1.rank,
            factorization='blocktt',
            auto_tensorize=False,
            in_tensorized_features=(8, 5, 10),
            out_tensorized_features=(8, 8, 8)
        )
        
        compressed_critic.fc2 = FactorizedLinear.from_linear(
            original_critic.fc2, 
            rank=compressed_critic.fc2.rank,
            factorization='blocktt',
            auto_tensorize=False,
            in_tensorized_features=(8, 8, 8),
            out_tensorized_features=(4, 8, 8)
        )
        
        # Copy fc3
        compressed_critic.fc3.weight.copy_(original_critic.fc3.weight)
        compressed_critic.fc3.bias.copy_(original_critic.fc3.bias)

def count_parameters(model):
    return sum(p.numel() for p in model.parameters() if p.requires_grad)

if __name__ == "__main__":
    # Test the decomposition process
    import os, sys
    sys.path.append(os.path.abspath(os.path.join(os.path.dirname(__file__), '../../')))
    from qgan_factory.models.phantom_generator import ClassicalCritic
    
    orig = ClassicalCritic(400)
    comp = CompressedCritic(400, rank_fc1=8, rank_fc2=8)
    
    print(f"Original Params: {count_parameters(orig)}")
    print(f"Compressed Params: {count_parameters(comp)}")
    
    copy_weights_to_compressed(orig, comp)
    
    dummy_input = torch.randn(10, 400)
    out_orig = orig(dummy_input)
    out_comp = comp(dummy_input)
    
    # Check MSE difference
    mse = F.mse_loss(out_orig, out_comp)
    print(f"MSE between original and compressed dummy forward: {mse.item():.6f}")
