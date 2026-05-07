# Synz Phantom — Development Log & Agent Handoff

> **Purpose**: This file is the primary handoff document. If a new agent picks up this project, read this first before touching any code.

---

## Project Summary

Synz Phantom is a **3-codebase cybersecurity pipeline** adapted from Jeremy's own [QINR-QGAN-Crystal](https://github.com/xykoss4344/QINR-QGAN) architecture. The crystal QGAN generates synthetic crystal structures — Phantom adapts the same Split-Head quantum-classical WGAN-GP to generate **synthetic zero-day threat telemetry** instead.

**Three codebases:**
1. **QGAN Factory** (`qgan_factory/`) — Python/PyTorch/PennyLane. Trains the quantum GAN. ✅ BUILT
2. **Compression Engine** (`compression_engine/`) — Python/TensorLy. Compresses the Critic to <50MB ONNX. ❌ NOT STARTED
3. **Edge Interceptor** (`edge_interceptor/`) — C/C++. eBPF packet interception + ONNX Runtime inference. ❌ NOT STARTED

---

## Current State (as of 2026-05-07)

### What's Done

**Codebase 1 (QGAN Factory) is fully scaffolded and committed.** All source files are written and pushed to `main`. The codebase has NOT been test-run yet (no `pip install` or training execution).

### All Finalized Design Decisions

| # | Decision | Value | Rationale |
|---|----------|-------|-----------|
| 1 | Head dims | N=256 (network), M=128 (CPU), total **384** | 1D tabular. 4× scale from crystal's 90-dim. Avoids 45× jump to (64,64)=4096 which would bottleneck the quantum trunk. |
| 2 | QHead | **16-dim** binary slots | 8 protocol (TCP/UDP/ICMP/DNS/HTTP/HTTPS/SSH/**Modbus**) + 8 anomaly (BufferOverflow/SQLi/DMA/MemLeak/ROP/PrivEsc/DoS/PortScan) |
| 3 | Dataset | **CICIDS2017 / UNSW-NB15** pre-tabulated CSVs first, then custom synthetic | No raw PCAP parsing. Public datasets have clean flow-feature CSVs. |
| 4 | Ablation | **Mandatory** classical baseline | `classical_ablation.py` ships alongside quantum model for side-by-side loss curve comparison |
| 5 | Qubits | **6** (`hidden_features=6`) | Crystal default. Faster PennyLane simulation. Scale to 8 as future experiment. |
| 6 | Naming | **Critic** in code | WGAN-GP correct. Business docs can say "Discriminator" externally. |

### File Inventory (Codebase 1)

```
qgan_factory/
├── __init__.py
├── train.py                          # CLI entry point (argparse)
│                                       Usage: python -m qgan_factory.train --dummy --n_epochs 5
│                                       Flags: --classical (ablation mode), --dummy (synthetic data)
├── export_discriminator.py           # Extracts Critic .pt for compression engine
├── requirements.txt                  # torch, pennylane, pandas, scikit-learn, etc.
│
├── config/
│   └── default.yaml                  # All hyperparameters documented (not loaded at runtime yet — 
│                                       train.py uses argparse. YAML is reference only.)
├── models/
│   ├── __init__.py
│   ├── quantum_layers.py             # QuantumLayer + HybridLayer
│   │                                   - Direct port from QINR_Crystal.py
│   │                                   - 6-qubit StronglyEntanglingLayers, CZ imprimitive
│   │                                   - Data re-uploading via RZ between spectrum layers
│   │                                   - backprop diff method on default.qubit
│   │
│   ├── phantom_generator.py          # PQWGAN_CC_Phantom (container) + SplitHeadGenerator + ClassicalCritic
│   │                                   - Container holds generator + critic (same pattern as PQWGAN_CC_Crystal)
│   │                                   - Generator: trunk(HybridLayer×N → 256-dim) → network_head(256) + cpu_head(128)
│   │                                   - Critic: FC(400→512→256→1), LeakyReLU, no sigmoid
│   │                                   - Note: Critic input is 400 = data(384) + labels(16)
│   │
│   ├── qhead.py                      # PhantomQHead — 16-dim binary slot auxiliary classifier
│   │                                   - q_real_loss: BCE(slots) + 0.3*CE(counts) — used in D step
│   │                                   - q_fake_loss: 0.01*CE(counts) — used in G step
│   │                                   - _count_targets: derives integer counts from binary slots
│   │
│   └── classical_ablation.py         # Classical_CC_Phantom + ClassicalSplitHeadGenerator
│                                       - ClassicalTrunkLayer replaces HybridLayer (2-layer MLP)
│                                       - Identical split-head structure for fair ablation
│
├── training/
│   ├── __init__.py
│   ├── wgan_gp.py                    # train() function — full WGAN-GP loop
│   │                                   - Supports --classical flag for ablation
│   │                                   - n_critic=3, lambda_gp=10, Adam betas=(0.0, 0.9)
│   │                                   - Network MSE warmup (30 epochs, lambda=5.0)
│   │                                   - LR decay: *=0.99 every 10 epochs
│   │                                   - Plateau detection (W-loss range over window)
│   │                                   - Saves CSV loss history + .pt checkpoints
│   │
│   └── losses.py                     # compute_gradient_penalty() for WGAN-GP
│                                       - Operates on flat conditioned vectors (data+labels)
│                                       - NOT 4D image tensors like original WGAN-GP paper
│
└── data/
    ├── __init__.py
    ├── loaders.py                    # load_cicids_dataset() — CSV loader
    │                                   - MinMaxScaler to [0,1] (Sigmoid output range)
    │                                   - Pads/truncates features to 384 dims
    │                                   - _map_labels_to_slots() maps attack strings → 16-dim binary
    │
    └── synthesize_baseline.py        # generate_dummy_data() — random data for testing
                                        - 2000 samples, 384-dim, sparse binary labels
                                        - 1-3 protocol slots active, 0-2 anomaly slots
```

### Architecture Reference (Where Things Came From)

The source QGAN code lives at `c:\Users\Jeremy\Documents\Projects\qgan\QINR-QGAN-Crystal\QGAN-QIREN-2024-MNIST\`.

| Phantom File | Source File | What Changed |
|---|---|---|
| `quantum_layers.py` | `models/QINR_Crystal.py` (QuantumLayer, HybridLayer) | Nothing — identical port |
| `phantom_generator.py` | `models/QINR_Crystal.py` (PQWGAN_CC_Crystal, Hybridren, ClassicalCritic) | Head dims: cell(6)+atom(84)=90 → network(256)+cpu(128)=384 |
| `qhead.py` | `train_crystal.py` (QHead class) | Slots: 28 atom types → 16 (8 protocol + 8 anomaly) |
| `classical_ablation.py` | `models/Classical_Crystal.py` | Same head dim changes as phantom_generator.py |
| `wgan_gp.py` | `train_crystal.py` (train function) | Dataset loading changed, cell MSE → network MSE, same training dynamics |
| `losses.py` | `utils/wgan.py` (compute_gradient_penalty) | Adapted from 4D images to flat 1D vectors |

### What's NOT Done Yet

1. **No test run** — Dependencies not installed, no training attempted
2. **Compression Engine** (Codebase 2) — TensorLy TT decomposition + ONNX export
3. **Edge Interceptor** (Codebase 3) — C/C++ eBPF + ONNX Runtime + GPIO kill switch
4. **Evaluation scripts** (`qgan_factory/evaluation/`) — validate.py, visualize.py not yet written
5. **YAML config loader** — default.yaml exists but train.py uses argparse only (YAML is documentation)

### How to Continue

**Next immediate step**: Build Codebase 2 (Compression Engine). See `IMPLEMENTATION_PLAN.md` → "Codebase 2" section for full spec. It takes the Critic `.pt` checkpoint from Codebase 1 and compresses it via TensorLy TT-SVD to an ONNX file under 50MB.

**To test Codebase 1**:
```bash
cd c:\Users\Jeremy\Documents\Projects\Synz_Phantom
pip install -r qgan_factory/requirements.txt
python -m qgan_factory.train --dummy --n_epochs 5
```

---

## Commit History

### `73bf400` — feat: QGAN Model Factory (Codebase 1)
**Date**: 2026-05-07
**Files**: 20 changed, 1416 insertions

Built the entire QGAN Factory codebase:
- Ported QuantumLayer + HybridLayer from QINR_Crystal.py (6-qubit PQC, unchanged)
- Adapted SplitHeadGenerator: cell_head(6) + atom_head(84) → network_head(256) + cpu_head(128)
- Created PhantomQHead: 16-dim binary slots (8 protocol including Modbus, 8 anomaly categories)
- Ported WGAN-GP training loop from train_crystal.py with all dynamics preserved
- Built CICIDS2017/UNSW-NB15 CSV loader + dummy synthetic data generator
- Created CLI entry point, hyperparameter config, Critic export script
- Built classical ablation baseline for quantum advantage proof
- Added README, DEVLOG, .gitignore
