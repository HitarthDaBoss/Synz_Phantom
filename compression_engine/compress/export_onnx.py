import torch
import os

def export_to_onnx(model, dummy_input, output_path="synz_phantom.onnx"):
    """
    Export the compressed PyTorch module to an ONNX file.
    
    Codebase 3 (Edge Interceptor) expects:
    - Input: 'input_tensor' (batch_size, 384)
    - Output 1: 'anomaly_score' (batch_size, 1)
    - Output 2: 'diagnostic_logits' (batch_size, 16)
    """
    model.eval()
    model.cpu() # Export from CPU
    dummy_input = dummy_input.cpu()
    
    torch.onnx.export(
        model,                     # model being run
        dummy_input,               # model input (or a tuple for multiple inputs)
        output_path,               # where to save the model
        export_params=True,        # store the trained parameter weights inside the model file
        opset_version=14,          # the ONNX version to export the model to
        do_constant_folding=True,  # whether to execute constant folding for optimization
        input_names=['input_tensor'],
        output_names=['anomaly_score', 'diagnostic_logits'],
        dynamic_axes={
            'input_tensor': {0: 'batch_size'},
            'anomaly_score': {0: 'batch_size'},
            'diagnostic_logits': {0: 'batch_size'}
        }
    )
    
    size_mb = os.path.getsize(output_path) / (1024 * 1024)
    print(f"ONNX Model exported to {output_path}")
    print(f"File size: {size_mb:.2f} MB")
    return size_mb

if __name__ == "__main__":
    from tt_decompose import CompressedCritic
    model = CompressedCritic(384)
    dummy_x = torch.randn(1, 384)
    export_to_onnx(model, dummy_x, "dummy_compressed.onnx")
