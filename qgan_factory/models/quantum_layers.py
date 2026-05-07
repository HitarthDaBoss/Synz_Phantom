"""
Quantum circuit layers for the Synz Phantom QGAN.

Ported directly from QINR-QGAN-Crystal (models/QINR_Crystal.py).
Architecture:
  - StronglyEntanglingLayers with CZ imprimitive gates
  - Data re-uploading: input features re-encoded via RZ between spectrum layers
  - Optional noise injection (RX with random angle) for robustness testing
  - 6-qubit circuit (hidden_features=6)

No changes from the crystal version — identical quantum circuit.
"""

import pennylane as qml
import numpy as np
import torch
import torch.nn as nn


class QuantumLayer(nn.Module):
    """
    Parameterized Quantum Circuit (PQC) layer.

    Implements data re-uploading: for each spectrum layer, applies
    StronglyEntanglingLayers followed by RZ(input) on each wire.
    Final StronglyEntanglingLayers block after all re-uploading.
    Measures <Z> on all wires.

    Args:
        in_features: Number of qubits (= hidden_features dimension)
        spectrum_layer: Number of data re-uploading layers
        use_noise: Noise injection strength (0 = disabled)
    """

    def __init__(self, in_features, spectrum_layer, use_noise):
        super().__init__()

        self.in_features = in_features
        self.n_layer = spectrum_layer
        self.use_noise = use_noise

        def _circuit(inputs, weights1, weights2):
            for i in range(self.n_layer):
                qml.StronglyEntanglingLayers(
                    weights1[i],
                    wires=range(self.in_features),
                    imprimitive=qml.ops.CZ,
                )
                for j in range(self.in_features):
                    qml.RZ(inputs[..., j], wires=j)
            qml.StronglyEntanglingLayers(
                weights2,
                wires=range(self.in_features),
                imprimitive=qml.ops.CZ,
            )

            if self.use_noise != 0:
                for i in range(self.in_features):
                    rand_angle = np.pi + self.use_noise * np.random.rand()
                    qml.RX(rand_angle, wires=i)

            res = []
            for i in range(self.in_features):
                res.append(qml.expval(qml.PauliZ(i)))
            return res

        # PennyLane 0.38+ default.qubit auto-detects PyTorch/CUDA.
        # backprop vectorises over the full batch — faster than adjoint for small qubit counts.
        ql_device = qml.device("default.qubit", wires=in_features)
        weight_shape = {
            "weights1": (self.n_layer, 2, in_features, 3),
            "weights2": (2, in_features, 3),
        }

        self.qnode = qml.QNode(
            _circuit, ql_device, diff_method="backprop", interface="torch"
        )
        self.qnn = qml.qnn.TorchLayer(self.qnode, weight_shape)

    def forward(self, x):
        orgin_shape = list(x.shape[0:-1]) + [-1]
        if len(orgin_shape) > 2:
            x = x.reshape((-1, self.in_features))
        out = self.qnn(x)
        return out.reshape(orgin_shape)


class HybridLayer(nn.Module):
    """
    Classical-to-Quantum hybrid layer.

    Applies a classical Linear projection, then passes through
    the QuantumLayer (PQC). Used as the building block for the
    shared quantum trunk in the Split-Head generator.

    Args:
        in_features: Input dimension
        out_features: Output dimension (= number of qubits)
        spectrum_layer: Number of data re-uploading layers in the PQC
        use_noise: Noise injection strength
        bias: Whether the Linear layer has bias
        idx: Layer index (for debugging/logging)
    """

    def __init__(
        self, in_features, out_features, spectrum_layer, use_noise, bias=True, idx=0
    ):
        super().__init__()
        self.idx = idx
        self.clayer = nn.Linear(in_features, out_features, bias=bias)
        self.norm = nn.BatchNorm1d(out_features)
        self.qlayer = QuantumLayer(out_features, spectrum_layer, use_noise)

    def forward(self, x):
        x1 = self.clayer(x)
        out = self.qlayer(x1)
        return out
