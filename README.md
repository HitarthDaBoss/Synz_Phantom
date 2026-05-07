# Synz Phantom

**Quantum-Enhanced Zero-Day Threat Detection — From Synthetic Data to Bare-Metal Inference**

Synz Phantom is a three-stage cybersecurity pipeline that uses a quantum-classical hybrid GAN to generate synthetic zero-day threat telemetry, compresses the trained anomaly detector to under 50MB, and deploys it on bare-metal hardware for real-time network interception.

---

## Architecture Overview

```
┌─────────────────────────────────────────────────────────────────┐
│                    SYNZ PHANTOM PIPELINE                        │
│                                                                 │
│  ┌──────────────┐    ┌──────────────────┐    ┌───────────────┐  │
│  │  QGAN Model  │    │   Compression    │    │     Edge      │  │
│  │   Factory    │───▶│     Engine       │───▶│  Interceptor  │  │
│  │  (Python)    │    │    (Python)      │    │   (C/C++)     │  │
│  └──────────────┘    └──────────────────┘    └───────────────┘  │
│                                                                 │
│  Split-Head PQWGAN     TT Decomposition      eBPF + ONNX RT    │
│  + Classical Critic    → ONNX Export         + GPIO Kill Switch │
│  + QHead Supervision   Target: <50MB         Real-time packet   │
│                                               interception      │
└─────────────────────────────────────────────────────────────────┘
```

## Core Technology

| Component | Description |
|-----------|-------------|
| **Split-Head Generator** | Quantum-classical hybrid (PennyLane `StronglyEntanglingLayers` with CZ imprimitive + data re-uploading). Shared quantum trunk branches into a **Network Head** (256-dim flow statistics) and a **CPU Head** (128-dim latency vectors). |
| **Classical Critic** | WGAN-GP critic (FC: 400 → 512 → 256 → 1, LeakyReLU). No sigmoid — raw Wasserstein score. |
| **QHead** | InfoGAN-style auxiliary classifier. 16-dim binary slot vector: 8 protocol types (TCP/UDP/ICMP/DNS/HTTP/HTTPS/SSH/Modbus) + 8 anomaly categories (BufferOverflow/SQLi/DMA/MemLeak/ROP/PrivEsc/DoS/PortScan). |
| **Tensor Train Compression** | TensorLy TT-SVD on all Critic `nn.Linear` layers. Target: 90% parameter reduction → ONNX export under 50MB. |
| **Edge Interceptor** | eBPF XDP zero-copy packet parser → C++20 ONNX Runtime inference → libgpiod GPIO kill switch. |

## Origin

This architecture is adapted from [QINR-QGAN-Crystal](https://github.com/xykoss4344/QINR-QGAN), a quantum-classical hybrid WGAN-GP originally designed for crystal structure generation. The Split-Head pattern (cell geometry + atom positions) maps directly to cybersecurity (network flows + CPU telemetry), preserving the same architectural prior that prevents mode collapse across multi-domain data.

## Project Structure

```
Synz_Phantom/
├── qgan_factory/          # Codebase 1: QGAN Model Factory (Python/PyTorch/PennyLane)
│   ├── models/            # Generator, Critic, QHead, quantum layers
│   ├── training/          # WGAN-GP loop, loss functions
│   ├── data/              # CICIDS2017/UNSW-NB15 loaders
│   └── train.py           # CLI entry point
│
├── compression_engine/    # Codebase 2: TT Compression → ONNX (Python/TensorLy)
│   ├── compress/          # Weight extraction, TT decomposition, ONNX export
│   └── compress.py        # CLI entry point
│
├── edge_interceptor/      # Codebase 3: Bare-Metal Inference (C/C++)
│   ├── ebpf/              # XDP packet parser (kernel-space)
│   ├── src/               # User-space inference + kill switch
│   └── CMakeLists.txt     # Build system
│
└── docs/                  # Architecture docs, build guide
```

## Key Design Decisions

- **6-qubit circuits** (`hidden_features=6`) — proven on crystal domain, faster PennyLane simulation
- **384-dim output** (256 network + 128 CPU) — safe 4× scale from crystal's 90-dim, 1D tabular
- **CICIDS2017 / UNSW-NB15** datasets first, then custom synthetic zero-day generators
- **Mandatory classical ablation** — side-by-side loss curves prove quantum advantage empirically

## Requirements

### Codebase 1 (QGAN Factory)
```
Python 3.10+, PyTorch 2.0+, PennyLane 0.35+
```

### Codebase 2 (Compression Engine)
```
Python 3.10+, TensorLy 0.8+, ONNX 1.14+, ONNX Runtime 1.17+
```

### Codebase 3 (Edge Interceptor)
```
Linux (WSL2 for Windows dev), CMake 3.20+, clang/llvm, libbpf, libgpiod
```

## License

Proprietary — Synz Labs. All rights reserved.
