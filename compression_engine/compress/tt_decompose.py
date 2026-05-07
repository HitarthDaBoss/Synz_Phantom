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
    def __init__(self, input_dim=384, rank_fc1=8, rank_fc2=8):
        super().__init__()
        self.input_dim = input_dim
        
        # Causal Cross-Attention Bridge
        self.cross_attn = nn.MultiheadAttention(
            embed_dim=16, num_heads=4, kdim=8, vdim=8, batch_first=True
        )
        
        # fc1: 384 -> 512
        # Tensorize: 384 = 8 * 6 * 8
        #            512 = 8 * 8 * 8
        self.fc1 = FactorizedLinear(
            in_tensorized_features=(8, 6, 8), 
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
        
        # Output heads (Not tensorized, too small to benefit)
        self.validity_head = nn.Linear(256, 1)
        self.diagnostic_head = nn.Linear(256, 16)

    def forward(self, x):
        batch = x.shape[0]
        
        # Split features for attention processing
        net_flat = x[:, :256]
        cpu_flat = x[:, 256:384]
        
        # Reshape to (batch, seq_len, features). T=16.
        net_seq = net_flat.view(batch, 16, 16)
        cpu_seq = cpu_flat.view(batch, 16, 8)
        
        # Cross-Attention: Query = network, Key/Value = cpu
        attn_out, _ = self.cross_attn(query=net_seq, key=cpu_seq, value=cpu_seq)
        net_seq = net_seq + attn_out
        
        # Flatten and concatenate
        h = torch.cat([net_seq.flatten(start_dim=1), cpu_seq.flatten(start_dim=1)], dim=1)
        
        h = F.leaky_relu(self.fc1(h), 0.2)
        h = F.leaky_relu(self.fc2(h), 0.2)
        
        validity = self.validity_head(h)
        diagnostic = self.diagnostic_head(h)
        
        return validity, diagnostic

def copy_weights_to_compressed(original_critic, compressed_critic):
    """
    A helper to directly decompose and load weights into the TLLinear modules
    from the original linear modules.
    TLLinear.factorize() handles the TT-SVD internally.
    """
    with torch.no_grad():
        # Copy cross_attn
        compressed_critic.cross_attn.load_state_dict(original_critic.cross_attn.state_dict())
        
        # Use from_linear to instantiate a new factorized linear initialized from the original
        compressed_critic.fc1 = FactorizedLinear.from_linear(
            original_critic.fc1, 
            rank=compressed_critic.fc1.rank,
            factorization='blocktt',
            auto_tensorize=False,
            in_tensorized_features=(8, 6, 8),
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
        
        # Copy output heads
        compressed_critic.validity_head.weight.copy_(original_critic.validity_head.weight)
        compressed_critic.validity_head.bias.copy_(original_critic.validity_head.bias)
        compressed_critic.diagnostic_head.weight.copy_(original_critic.diagnostic_head.weight)
        compressed_critic.diagnostic_head.bias.copy_(original_critic.diagnostic_head.bias)

def count_parameters(model):
    return sum(p.numel() for p in model.parameters() if p.requires_grad)

if __name__ == "__main__":
    # Test the decomposition process
    import os, sys
    sys.path.append(os.path.abspath(os.path.join(os.path.dirname(__file__), '../../')))
    from qgan_factory.models.phantom_generator import ClassicalCritic
    
    orig = ClassicalCritic(384)
    comp = CompressedCritic(384, rank_fc1=8, rank_fc2=8)
    
    print(f"Original Params: {count_parameters(orig)}")
    print(f"Compressed Params: {count_parameters(comp)}")
    
    copy_weights_to_compressed(orig, comp)
    
    dummy_input = torch.randn(10, 384)
    out_orig_validity, out_orig_diag = orig(dummy_input)
    out_comp_validity, out_comp_diag = comp(dummy_input)
    
    # Check MSE difference
    mse = F.mse_loss(out_orig_validity, out_comp_validity) + F.mse_loss(out_orig_diag, out_comp_diag)
    print(f"MSE between original and compressed dummy forward: {mse.item():.6f}")
