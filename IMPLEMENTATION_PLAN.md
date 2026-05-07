# Synz Phantom — Technical Implementation Plan

> **Workspace**: `c:\Users\Jeremy\Documents\Projects\Synz_Phantom`
>
> **Foundation**: Adapted from Jeremy's QINR-QGAN-Crystal architecture (`c:\Users\Jeremy\Documents\Projects\qgan\QINR-QGAN-Crystal`)

---

## The Core Idea

Your QINR-QGAN project already solves the hard problem: a **quantum-classical hybrid WGAN-GP** with a **Split-Head generator** that synthesizes structured multi-domain data (cell geometry + atom positions). Synz Phantom adapts this exact architecture to a new domain — instead of generating crystal structures, we generate **synthetic zero-day threat telemetry** (network flows + CPU behavior).

### Architecture Mapping: Crystal → Cybersecurity

| Your Crystal Architecture | Synz Phantom Adaptation |
|---|---|
| `PQWGAN_CC_Crystal` | `PQWGAN_CC_Phantom` |
| **Shared quantum trunk** (HybridLayer × N → 256-dim) | **Same** — quantum trunk processes entangled noise |
| **Cell head** (256 → 64 → **6**, Sigmoid) — cell lengths + angles | **Network head** (256 → 512 → **256**, Sigmoid) — flow statistics vector |
| **Atom head** (256 → 512 → 256 → **84**, Sigmoid) — fractional coords | **CPU head** (256 → 256 → **128**, Sigmoid) — execution latency vector |
| Output: `cat([cell, atoms])` → **(batch, 90)** | Output: `cat([network, cpu])` → **(batch, 384)** |
| `ClassicalCritic` (FC: input → 512 → 256 → 1) | **Same architecture** — Wasserstein score, no sigmoid |
| `QHead` (slot BCE + count CE, 28-dim) — crystal composition | **Adapted QHead** (16-dim) — 8 protocol slots + 8 anomaly slots |
| `train_crystal.py` WGAN-GP loop | **Same loop** — CICIDS2017 / UNSW-NB15 data pipeline |

> [!IMPORTANT]
> The key insight: your Split-Head design (separate `cell_head` and `atom_head` branching from a shared quantum trunk) maps directly to cybersecurity. The cell head learns **global structure** (network topology / packet patterns), while the atom head learns **local detail** (individual CPU operations / latencies). Keeping them separate lets WGAN gradients independently steer both domains — the same architectural prior that prevents cell-param collapse in crystals prevents mode collapse between network and CPU telemetry.

---

## Preserved Components (Direct Carry-Over)

These are copied directly from your QINR-QGAN codebase with minimal changes:

### From `models/QINR_Crystal.py`

| Component | What It Does | Changes for Phantom |
|-----------|-------------|-------------------|
| `QuantumLayer` | `StronglyEntanglingLayers` with CZ imprimitive, data re-uploading via `RZ`, optional noise injection (`RX`) | **None** — identical quantum circuit |
| `HybridLayer` | `Linear → QuantumLayer` (classical projection into quantum circuit) | **None** — identical |
| `ClassicalCritic` | FC: `input → 512 → 256 → 1`, LeakyReLU(0.2) | Input dim changes from `90 + 28` to `384 + 16 = 400` |
| `Hybridren` (Split-Head) | Shared trunk → `cell_head` + `atom_head` → `cat()` | `network_head(256)` + `cpu_head(128)` → `cat()` → `(batch, 384)` |

### From `train_crystal.py`

| Component | What It Does | Changes for Phantom |
|-----------|-------------|-------------------|
| WGAN-GP training loop | `n_critic=3`, `lambda_gp=10`, Adam `betas=(0.0, 0.9)` | **None** — identical training dynamics |
| `compute_gradient_penalty()` | Interpolated samples + gradient norm penalty | Adapt from flat vector (Crystal) — already works for flat vectors |
| `QHead.q_real_loss()` | BCE (slot occupancy) + 0.3 × CE (counts) on real data | 16-dim slots: 8 protocol (TCP/UDP/ICMP/DNS/HTTP/HTTPS/SSH/Modbus) + 8 anomaly (BufferOverflow/SQLi/DMA/MemLeak/ROP/PrivEsc/DoS/PortScan) |
| `QHead.q_fake_loss()` | 0.01 × CE (counts) on generated data | Same weight, count targets = sum of each 8-slot group |
| Cell MSE warmup | `cell_w = min(1.0, epoch / warmup_cell) * lambda_cell` | Rename to "network structure MSE warmup" — same ramp |
| LR decay | `*= 0.99` every 10 epochs | **None** |
| Plateau detection | W-loss range over configurable window | **None** |
| Checkpointing | Save G, D, Q-Head state + epoch | **None** |

### From `modules.py`

The `Hybridren`, `FFN`, `Siren`, `SineLayer` family are available as alternative trunk architectures. The plan uses `HybridLayer` (quantum) as default, with `ClassicalTrunkLayer` from `Classical_Crystal.py` as the ablation baseline.

### From `QGCC.py` (Patch-based Quantum Generator)

The patch-based `QuantumGenerator` (sub-generators producing image patches, then post-processed through FC layers) is a **secondary reference** — useful if we decide Head 1 should produce 2D packet-flow "images" rather than flat vectors. This would mean each sub-generator circuit produces a spatial patch of the traffic matrix.

---

## Proposed Directory Structure

```
Synz_Phantom/
├── IMPLEMENTATION_PLAN.md
├── README.md
├── .gitignore
│
├── qgan_factory/                         # Codebase 1: Adapted from QINR-QGAN-Crystal
│   ├── requirements.txt
│   ├── config/
│   │   └── default.yaml                  # Mirrors train_crystal.py argparse defaults
│   ├── data/
│   │   ├── loaders.py                    # CICIDS2017 / UNSW-NB15 CSV DataLoader (replaces pickle loader)
│   │   └── synthesize_baseline.py        # Generate D_benign / D_primitives
│   ├── models/
│   │   ├── quantum_layers.py             # QuantumLayer + HybridLayer (from QINR_Crystal.py)
│   │   ├── phantom_generator.py          # PQWGAN_CC_Phantom (adapted Hybridren)
│   │   ├── critic.py                     # ClassicalCritic (from QINR_Crystal.py)
│   │   ├── qhead.py                      # Adapted QHead (protocol slots + anomaly counts)
│   │   └── classical_ablation.py         # Classical baseline (from Classical_Crystal.py)
│   ├── training/
│   │   ├── wgan_gp.py                    # Training loop (from train_crystal.py)
│   │   └── losses.py                     # gradient_penalty, Q-head losses
│   ├── evaluation/
│   │   ├── validate.py                   # True-positive benchmarks
│   │   └── visualize.py                  # Loss curves, sample inspection
│   ├── train.py                          # CLI entry point
│   └── export_discriminator.py           # Save Critic weights for Codebase 2
│
├── compression_engine/                   # Codebase 2: TT Decomposition → ONNX
│   ├── requirements.txt
│   ├── config/
│   │   └── compression.yaml
│   ├── compress/
│   │   ├── extract_weights.py            # Pull weight tensors from Critic .pt
│   │   ├── tt_decompose.py               # TensorLy TT-SVD on all Linear layers
│   │   ├── validate_accuracy.py          # Verify ≥99% TP after compression
│   │   └── export_onnx.py               # Compressed model → ONNX (<50MB)
│   ├── compress.py                       # CLI entry point
│   └── benchmarks/
│       └── size_accuracy_sweep.py        # Compression ratio vs accuracy sweep
│
├── edge_interceptor/                     # Codebase 3: C/C++ Bare-Metal Inference
│   ├── CMakeLists.txt
│   ├── ebpf/
│   │   ├── CMakeLists.txt
│   │   ├── xdp_intercept.c              # eBPF XDP packet parser (kernel-space)
│   │   └── xdp_intercept.h              # Shared packet_meta_t struct
│   ├── src/
│   │   ├── main.cpp                      # Entry point + main loop
│   │   ├── packet_reader.cpp/.h          # libbpf ring-buffer consumer
│   │   ├── inference_engine.cpp/.h       # ONNX Runtime model loader (from AquaLock pattern)
│   │   ├── kill_switch.cpp/.h            # libgpiod GPIO controller
│   │   └── metrics.cpp/.h               # Performance counters
│   ├── include/
│   │   └── common.h
│   └── tests/
│       ├── test_inference.cpp
│       └── test_packet_parse.cpp
│
└── docs/
    ├── architecture.md
    └── build_guide.md
```

---

## Codebase 1: QGAN Model Factory (The Generator)

### Architecture: Adapted Split-Head Hybridren

```mermaid
graph TD
    subgraph Generator["PQWGAN_CC_Phantom — Split-Head Generator"]
        Input["z (noise) + labels<br/>dim: z_dim + label_dim"] --> Trunk

        subgraph Trunk["Shared Quantum Trunk (from QINR_Crystal.py)"]
            HL1["HybridLayer 1<br/>(Linear → QuantumLayer)"]
            HL2["HybridLayer 2<br/>(Linear → QuantumLayer)"]
            Proj1["Linear hidden→128 + LeakyReLU"]
            Proj2["Linear 128→256 + LeakyReLU"]
            HL1 --> HL2 --> Proj1 --> Proj2
        end

        Trunk --> NetHead["Network Head<br/>256 → 512 → 256<br/>(Sigmoid)"]
        Trunk --> CPUHead["CPU Head<br/>256 → 256 → 128<br/>(Sigmoid)"]
        NetHead --> Cat["cat network, cpu"]
        CPUHead --> Cat
        Cat --> Output["Output: batch, 384"]
    end

    style HL1 fill:#6c3fc7,color:#fff
    style HL2 fill:#6c3fc7,color:#fff
    style NetHead fill:#0d7377,color:#fff
    style CPUHead fill:#0d7377,color:#fff
```

### Key File: `models/phantom_generator.py`

This is a direct adaptation of your `PQWGAN_CC_Crystal` class:

```python
class PQWGAN_CC_Phantom():
    """
    Adapted from PQWGAN_CC_Crystal (QINR_Crystal.py).
    
    Crystal domain → Cybersecurity domain:
      cell_head (6 params)  → network_head (256 flow stats)
      atom_head (84 coords) → cpu_head (128 latency values)
      Total output: 384 (vs crystal's 90)
    """
    def __init__(self, input_dim_g, output_dim, input_dim_d,
                 hidden_features, hidden_layers, spectrum_layer, use_noise,
                 network_dim=256, cpu_dim=128):
        self.output_dim = output_dim  # 256 + 128 = 384
        self.critic = self.ClassicalCritic(input_dim_d)
        self.generator = self.SplitHeadGenerator(
            input_dim_g, hidden_features, hidden_layers,
            output_dim, spectrum_layer, use_noise,
            network_dim, cpu_dim
        )

    class SplitHeadGenerator(nn.Module):
        """
        Adapted from Hybridren in QINR_Crystal.py.
        
        Crystal version:
          trunk → cell_head(6) + atom_head(84) → cat → (batch, 90)
        
        Phantom version:
          trunk → network_head(256) + cpu_head(128) → cat → (batch, 384)
        
        Starting with 1D tabular vectors (not 2D images) to keep the quantum
        trunk's parameter space manageable — crystal was optimized for 90-dim
        output, so 384 is a 4x scale-up, not the 45x that (64,64) would be.
        
        Network head (256): flow statistics — packet sizes, inter-arrival times,
          TCP flag counts, flow duration, etc. (global structure = cell params)
        CPU head (128): microsecond latencies, cache-miss rates, register states
          (local detail = atom positions)
        """
```

### Key File: `models/qhead.py`

Adapted from your `QHead` in `train_crystal.py`:

```python
class PhantomQHead(nn.Module):
    """
    Adapted from QHead (train_crystal.py).
    
    Crystal version:
      Slot predictions: mg_slot(8) + mn_slot(8) + o_slot(12) = 28 binary logits
      Count predictions: mg_count(9) + mn_count(9) + o_count(13) = 31 classes
    
    Phantom version — 16-dim binary slot vector:
      Protocol Slots (8): TCP, UDP, ICMP, DNS, HTTP, HTTPS, SSH, Modbus
        → Binary occupancy per protocol (BCE loss)
        → Including Modbus directly supports OT/hardware wedge strategy
      
      Anomaly Slots (8): Buffer Overflow, SQL Injection, DMA Latency Spike,
        Memory Leak, ROP Chain, Privilege Escalation, DoS, Port Scan
        → Binary occupancy per threat primitive (BCE loss)
      
      Count predictions (2 groups):
        protocol_count: sum of protocol slots (0..8 classes, CE loss)
        anomaly_count: sum of anomaly slots (0..8 classes, CE loss)
    
    The Critic forces the Generator to output tensors that trigger
    specific combinations of these 16 slots — not random noise.
    """
    PROTOCOL_SLOTS = 8   # TCP, UDP, ICMP, DNS, HTTP, HTTPS, SSH, Modbus
    ANOMALY_SLOTS  = 8   # BufferOverflow, SQLi, DMA, MemLeak, ROP, PrivEsc, DoS, PortScan
    PROTOCOL_CLASSES = 9 # count 0..8
    ANOMALY_CLASSES  = 9 # count 0..8
```

### Training Loop: `training/wgan_gp.py`

Direct port of your `train_crystal.py` with these substitutions:

| Crystal (`train_crystal.py`) | Phantom (`wgan_gp.py`) |
|---|---|
| `pickle.load(dataset_path)` → coords + labels | CICIDS2017 / UNSW-NB15 CSV → flow features + labels |
| `data_dim = 90`, `label_dim = 28` | `data_dim = 384`, `label_dim = 16` |
| `l_cell = mse(fake[:, :6], real[:, :6])` | `l_network = mse(fake[:, :256], real[:, :256])` — network structure MSE |
| `cell_w warmup` (30 epochs) | Same warmup for network MSE |
| Everything else | **Identical** |

### Quantum Circuit (Unchanged)

Your `QuantumLayer` is carried over as-is:

```
Circuit per spectrum layer:
  StronglyEntanglingLayers(weights1[i], CZ imprimitive)
  → Data re-uploading: RZ(input[j]) on each wire
  
Final: StronglyEntanglingLayers(weights2, CZ imprimitive)
Optional: Noise injection RX(π + ε) per wire
Measurement: ⟨Z⟩ on all wires → output vector
```

- Weight shapes: `weights1: (n_layer, 2, n_qubits, 3)`, `weights2: (2, n_qubits, 3)`
- Diff method: `backprop` (PennyLane `default.qubit`)
- Default: `hidden_features=6` (6-qubit circuit), `spectrum_layer=2`

---

## Codebase 2: Compression Engine

### Pipeline

```mermaid
graph LR
    A["Trained ClassicalCritic<br/>.pt from Codebase 1"] --> B["Extract nn.Linear<br/>weight matrices"]
    B --> C["TT-SVD via TensorLy<br/>90% compression target"]
    C --> D["Rebuild compressed<br/>PyTorch model"]
    D --> E{"Accuracy ge 99%<br/>on validation set?"}
    E -->|Yes| F["Export ONNX<br/>target lt 50MB"]
    E -->|No| G["Relax TT ranks<br/>and retry"]
    G --> C

    style C fill:#c7793f,color:#fff
    style F fill:#2d8a4e,color:#fff
```

> [!NOTE]
> Only the **Critic** (discriminator) gets compressed and deployed. The Generator and its quantum circuits stay in the Python training environment. This means the ONNX export is **purely classical** — no quantum-fallback workaround needed (unlike AquaLock's hybrid export issue).

### Key Design: `compress/tt_decompose.py`

```python
"""
For each nn.Linear in ClassicalCritic:
  fc1: (512, 400) → TT factors    # input_dim = 384 data + 16 labels
  fc2: (256, 512) → TT factors  
  fc3: (1, 256) → TT factors (small, may skip)

Uses tensorly.decomposition.tensor_train()
Target: 90% parameter reduction
"""
```

---

## Codebase 3: Edge Interceptor (C/C++)

### Data Flow

```mermaid
graph TD
    subgraph Kernel["Linux Kernel Space"]
        NIC["Network Interface"] --> XDP["eBPF XDP Program<br/>xdp_intercept.c"]
        XDP --> Ring["eBPF Ring Buffer"]
    end

    subgraph User["User Space C++20"]
        Ring --> Reader["PacketReader<br/>libbpf"]
        Reader --> Tensor["Tensorize to vector of float"]
        Tensor --> ONNX["InferenceEngine<br/>ONNX Runtime — same pattern as AquaLock"]
        ONNX --> Score{"Score gt 0.95?"}
        Score -->|Yes| Kill["KillSwitch<br/>libgpiod GPIO HIGH"]
        Score -->|No| Pass["Pass through"]
    end

    style XDP fill:#c73f3f,color:#fff
    style ONNX fill:#6c3fc7,color:#fff
    style Kill fill:#c7793f,color:#fff
```

### Relationship to AquaLock

The C++ inference engine follows the same pattern as your `sentinel_engine.cpp`:

| AquaLock Sentinel | Synz Interceptor |
|---|---|
| Loads `aqualock_model.onnx` | Loads `synz_phantom.onnx` |
| Reads CSV rows as input vectors | Reads eBPF ring buffer payloads |
| Compares reconstruction MSE to threshold | Compares anomaly probability to 0.95 threshold |
| Visual dashboard (`drawDashboard`) | Metrics counters + optional dashboard |
| Safe-state = visual lockdown message | Safe-state = GPIO HIGH → physical relay cut |
| CMakeLists.txt FetchContent for ONNX Runtime | Same pattern, targeting Linux build |

> [!WARNING]
> **Platform**: Codebase 3 is **Linux-only** (eBPF, libgpiod). Dev on Windows requires WSL2. The eBPF program compiles with `clang -target bpf`.

---

## Phased Build Order

```mermaid
graph LR
    subgraph P1["Phase 1: QGAN Factory"]
        A1["1a. Port QuantumLayer +<br/>HybridLayer from QINR_Crystal"] --> A2["1b. Build SplitHeadGenerator<br/>network_head + cpu_head"]
        A2 --> A3["1c. Adapt QHead +<br/>training loop"]
        A3 --> A4["1d. Train on data,<br/>export Critic .pt"]
    end

    subgraph P2["Phase 2: Compression"]
        B1["2a. Extract Critic weights"] --> B2["2b. TT decomposition"]
        B2 --> B3["2c. Validate accuracy"] --> B4["2d. Export ONNX"]
    end

    subgraph P3["Phase 3: Edge Interceptor"]
        C1["3a. eBPF XDP program"] --> C2["3b. C++ packet reader"]
        C2 --> C3["3c. ONNX inference<br/>AquaLock pattern"]
        C3 --> C4["3d. GPIO kill switch"]
    end

    A4 --> B1
    B4 --> C3

    style A1 fill:#6c3fc7,color:#fff
    style B2 fill:#c7793f,color:#fff
    style C1 fill:#c73f3f,color:#fff
```

| Step | What Gets Built | Source Reference | Artifact |
|------|----------------|-----------------|----------|
| **1a** | `quantum_layers.py` | Copy from `QINR_Crystal.py` QuantumLayer + HybridLayer | Runnable quantum layer |
| **1b** | `phantom_generator.py`, `critic.py` | Adapt `PQWGAN_CC_Crystal.Hybridren` + `ClassicalCritic` | Generator with new head dims |
| **1c** | `qhead.py`, `wgan_gp.py`, `losses.py` | Adapt `QHead` + `train_crystal.py` | Full training loop |
| **1d** | `train.py`, `loaders.py` | New data pipeline | Trained `.pt` checkpoint |
| **2a-2d** | Compression pipeline | New (TensorLy) | `synz_phantom.onnx` (<50MB) |
| **3a-3d** | Edge interceptor | `sentinel_engine.cpp` pattern + new eBPF | `synz_interceptor` binary |

---

## Resolved Decisions

All four design questions have been answered:

### 1. Head Output Dimensions — **N=256, M=128 (total 384)**

Starting with 1D tabular vectors, not 2D images. Jumping to `(64,64)` = 4096 dims would be a 45× scale-up from crystal's 90-dim output, risking vanishing gradients through the quantum trunk. 384 is a safe 4× increase.

- **Network head (N=256)**: Flow statistics vector — packet sizes, inter-arrival times, TCP flag counts, flow duration. Rich enough for meaningful telemetry without crashing the quantum trunk.
- **CPU head (M=128)**: Microsecond latencies, cache-miss rates, register states. Close enough in scale to N=256 that Wasserstein loss won't skew toward one head.

### 2. QHead Labels — **16-dim binary slot vector**

| Group | Slots | Values |
|-------|-------|--------|
| **Protocol (8)** | TCP, UDP, ICMP, DNS, HTTP, HTTPS, SSH, **Modbus** | Binary occupancy (BCE) |
| **Anomaly (8)** | Buffer Overflow, SQL Injection, DMA Latency Spike, Memory Leak, ROP Chain, Privilege Escalation, DoS, Port Scan | Binary occupancy (BCE) |
| **Counts (2)** | `protocol_count` (0..8), `anomaly_count` (0..8) | Multi-class (CE) |

Modbus inclusion directly supports the OT/hardware wedge strategy from Day 1.

### 3. Dataset — **CICIDS2017 / UNSW-NB15 first, then custom synthetic**

No raw PCAP parsing. These public datasets provide pre-tabulated CSVs with exact flow features (Flow Duration, Total Fwd Packets, etc.) that feed directly into the dataloader. Once the model learns the baseline, custom synthetic generators (like AquaLock's dummy SWaT) will produce zero-day edge cases that don't exist in public datasets.

### 4. Classical Ablation — **Non-negotiable, carry over immediately**

`classical_ablation.py` with `ClassicalTrunkLayer` replacing `HybridLayer` ships alongside the quantum model. Side-by-side loss curves provide empirical proof that classical WGAN-GP suffers mode collapse on discrete cyber data while the Split-Head PQWGAN maps the Hilbert space successfully. This transforms "quantum advantage" from buzzword to mathematically proven moat.

### 5. Qubit Count — **6 qubits (`hidden_features=6`)**

Matching the crystal default. 6-qubit circuits are proven, iterate faster (PennyLane simulation scales ~exponentially), and the trunk already projects to 256-dim via classical layers after the quantum bottleneck. If 6 converges well on CICIDS data, the speed advantage wins. Scaling to 8 remains a future ablation experiment.

### 6. Terminology — **Critic** (matching QINR-QGAN codebase)

Code uses `ClassicalCritic` consistently — technically correct for WGAN-GP (unbounded score, no sigmoid). Business docs can use "Discriminator" externally.

> [!NOTE]
> **All design decisions are finalized. The plan is ready for execution.**

---

## Verification Plan

### Automated Tests

| Codebase | Test | Command |
|----------|------|---------|
| QGAN Factory | Generator output shapes match `(batch, 384)` | `python -m pytest qgan_factory/tests/ -v` |
| QGAN Factory | QHead predicts 16-dim slot vector correctly | `python -m pytest -k qhead` |
| QGAN Factory | Classical ablation runs identical loop (no quantum) | `python train.py --classical --n_epochs 5` |
| QGAN Factory | Full training loop (5 epochs, CICIDS2017 subset) | `python train.py --n_epochs 5 --dataset cicids` |
| Compression | TT decomposition preserves Critic output | `python -m pytest compression_engine/tests/` |
| Compression | Compress, export, validate accuracy at least 99% | `python compress.py --validate` |
| Edge Interceptor | ONNX inference on dummy 384-dim tensor | `ctest --test-dir build` |
| Edge Interceptor | CMake build (Linux/WSL2) | `cmake --build build` |

### Manual Verification

- Compare Phantom loss curves (quantum vs classical ablation) side-by-side
- Verify ONNX file size under 50MB
- On Linux: verify eBPF program loads without kernel verifier errors
