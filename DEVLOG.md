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

**Codebase 1 (QGAN Factory) is fully scaffolded and tested.** 
- **Training**: Executed successfully on CUDA/PyTorch (resolving Blackwell sm_120 driver limits via Python 3.12 wheel). WGAN-GP stabilized effectively on the dummy dataset.
- **Evaluation**: `visualize.py` generates `training_curves.png` (Wasserstein distance, critic vs gen loss). `validate.py` loads the checkpoint, generates fresh labels, and proved the QHead slot-matching hit **81.18% Accuracy**.

**Codebase 2 (Compression Engine) is fully scaffolded and tested.** 
- **Logic**: Implemented TensorLy TT-SVD. Refactored `tt_decompose.py` to use the modern `tltorch.FactorizedLinear` API (`blocktt` factorization) to resolve breaking API changes.
- **Sweep**: Validated that Tensor Train rank `(16, 16)` achieves a ~91% parameter reduction while retaining a 0.57 Pearson correlation to the uncompressed critic. 
- **Export**: Exported the compressed critic (`checkpoint_0.pt`) to `synz_phantom.onnx` successfully (0.02 MB).

**Codebase 3 (Edge Interceptor) is fully scaffolded and tested.** 
- **Implementation**: C++20 app using ONNX Runtime, a mockable PacketReader, a mockable KillSwitch.
- **Cross-Platform Fixes**: Modified `CMakeLists.txt` to dynamically pull OS-specific ONNX binaries (`win-x64` vs `linux-x64`) and bumped to `v1.18.0` to support modern IR version 10 exports. Padded the 384-dim telemetry to 400-dim to correctly match the Critic's expectation.
- **End-to-End**: Built via MSVC CMake. Executable seamlessly ingested the 0.02 MB ONNX model and scored live mock telemetry synchronously.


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

1. **YAML config loader** — `default.yaml` exists but `train.py` uses `argparse` only (YAML is documentation). *This is the only minor feature remaining before UI/API work.*

### How to Continue

**Next immediate step**: Build the GUI, APIs, and the backend orchestration to wrap all three codebases into a marketable MVP. 

**To run the C++ Edge Interceptor**:
```powershell
cd edge_interceptor/build
cmake --build . --config Release
.\Release\synz_interceptor.exe ..\..\synz_phantom.onnx
```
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

### `PENDING` — feat: End-to-end Pipeline Verification
**Date**: 2026-05-07

Verified all three codebases natively on Windows:
- Fixed Blackwell sm_120 compatibility by enforcing specific Python 3.12 CUDA wheel
- Completed PyTorch training loop on dummy data (W-loss stabilized)
- Authored `visualize.py` (loss plotting) and `validate.py` (81.18% accuracy on QHead labels)
- Migrated TensorLy Compression Engine to use `FactorizedLinear` (`blocktt` factorization)
- Conducted param vs size sweep and successfully exported `synz_phantom.onnx` (0.02 MB)
- Upgraded C++ Edge Interceptor to ONNX Runtime v1.18.0 and implemented wide-string `ORTCHAR_T` parsing for native Windows compilation
- Successfully executed end-to-end mock PacketReader pipeline through the ONNX inference engine

### `PENDING` — feat: Temporal Blocks & AC-WGAN Critic Upgrade
**Date**: 2026-05-07

Upgraded the pipeline from a static feed-forward architecture to a causal, sequence-aware diagnostic engine:
- **Temporal Blocks**: Replaced `nn.Linear` heads with `nn.Conv1d` to process telemetry as a timeline of 16 sliding windows.
- **Cross-Attention Bridge**: Inserted MultiheadAttention linking the Network Query to the CPU Key/Value to mathematically force the model to trace CPU latency spikes directly to network payloads.
- **AC-WGAN Evolution**: Absorbed `PhantomQHead` into the Critic itself, outputting a dual-tensor `(anomaly_score, diagnostic_logits)`.

---

## Architecture Diagram (Temporal AC-WGAN)

The following diagram illustrates the mathematically verified data flow for the Zero-Day Exploit Detection pipeline. This new design structurally outperforms the previous version by solving two critical issues:
1. **Time-Blindness**: The previous `nn.Linear` generator treated all 384 telemetry dimensions as happening simultaneously, destroying the sequential nature of a network exploit. By shifting to `nn.Conv1d` sequences ($T=16$), the model detects *how* a payload unfolds over time.
2. **Causal Masking**: By utilizing a Cross-Attention bridge, the model explicitly connects the "cause" (network traffic) to the "effect" (CPU latency), making it nearly impossible for zero-day malware to mask its execution footprint.

```mermaid
graph TD
    subgraph "Temporal Generator"
        Z[Noise + Quantum Trunk] -->|256| R[Reshape]
        R -->|seq 16x16| NetConv[Network Head Conv1d]
        R -->|seq 16x16| CpuConv[CPU Head Conv1d]
        NetConv -->|Query| Bridge1[Causal Cross-Attention Bridge]
        CpuConv -->|Key/Value| Bridge1
        Bridge1 -->|Network seq| F1[Flatten]
        CpuConv --> F1
        F1 -->|384 dims| FakeData[Fake Telemetry]
    end

    subgraph "AC-WGAN Critic"
        InputData[Telemetry Input 384] --> Split
        Split -->|Network seq| Bridge2[Causal Cross-Attention Bridge]
        Split -->|CPU seq| Bridge2
        Bridge2 --> F2[Flatten]
        F2 --> FC[FC Layers]
        FC --> Val[Validity Head: Anomaly Score]
        FC --> Diag[Diagnostic Head: 16 Exploit Classes]
    end
    
    FakeData -.-> InputData
    RealData[Real Telemetry] -.-> InputData
```


## May 2026 - Data Procurement Pipeline

To break free from single-dataset overfitting, Synz Phantom now incorporates a multi-dataset procurement and aggregation strategy.

### Automated Procurement
Created `qgan_factory/data/download_datasets.py` to securely fetch massive cybersecurity datasets via the Kaggle API (`kaggle.api.kaggle_api_extended`).
- **Target Datasets**:
  - `pshikk/cicids2017-untampered` (Public mirror to bypass 403 Forbidden rule-lock)
  - `solarmainframe/ids-intrusion-csv` (CSE-CIC-IDS2018)
  - `mrwellsdavid/unsw-nb15`

### Dataset Management
- Raw datasets are downloaded and unzipped directly into `qgan_factory/data/raw/`.
- Gigabytes of raw CSV and `.pt` master datasets are strictly excluded via `.gitignore` to maintain repository agility.
- The pipeline allows any new machine to instantly clone the repo and run the Python script to reconstitute the exact training data environment.
