# SYNZ SECURITY: MASTER WORKSPACE CONTEXT & ARCHITECTURE

> **System Directive**: This is the primary context document for the Synz Security cyber-kinetic active defense ecosystem, designed for enterprise Operational Technology (OT) and critical infrastructure. 

## 1. The Core Mission
We are building a "bump-in-the-wire" hardware appliance that stops zero-day ransomware inside the network cable before it reaches the target CPU. 
* We do not build passive firewalls that send alerts. 
* We use a proprietary Split-Head Quantum Generative Adversarial Network (QGAN) to mathematically detect mutated payloads.
* We execute the network interception at Ring -1 in under 50 microseconds.
* When a lethal threat is detected, the software physically triggers a Normally Closed (NC) Solid-State Relay via a GPIO pin to sever the ethernet connection.

## 2. The Hardware Context
The code executes on custom Carrier Boards (Synz Intercept and Synz Micro) housing ARM/x86 System-on-Modules (SoMs). 
* Dual Gigabit Ethernet PHYs.
* Physical wire-cut relay hardwired to a specific GPIO pin on the SoM. 
* C++ code must interact with bare metal using memory-mapped I/O (e.g., `libgpiod`).

## 3. The Software Architecture

### A. Synz Phantom (The Edge Execution Engine)
The ultra-low-latency interceptor running on the physical appliance (`edge_interceptor/`).
* **The Packet Parser (C)**: eBPF (XDP) programs running inside the NIC driver. Lockless, zero-copy, using LRU Hash Maps for connection state tracking.
* **The Orchestrator (C++)**: User-space engine polling eBPF maps, formatting packet metadata into a tensor.
* **The Brain (C++ / ONNX Runtime)**: Loads pre-trained PyTorch models directly into CPU L1/L2 cache for sub-50 microsecond inference.
* **The Trigger (C++)**: Evaluates the Wasserstein anomaly score. If threshold breached, pulls GPIO pin high via `libgpiod` to snap the physical relay.

### B. Host Telemetry Agent (The Second AI Head)
A stealthy agent deployed on vulnerable factory servers.
* **The Probe (x86 Assembly / C++)**: Reads Hardware Performance Counters (PMUs) to detect ransomware detonation (L1/L2 cache misses, massive branch mispredictions).
* **The Transport**: Packages telemetry into lightweight UDP streams back to the Synz Intercept node.

### C. Synz Core (The Air-Gapped Cloud & Control Plane)
The localized enterprise server that handles heavy lifting, AI training, and UI.
* **The Foundry (Python / PyTorch)**: Runs the WGAN-GP training loop, Digital Twin RL environment, and TT model compression (`qgan_factory/`).
* **The Dashboard (C# / .NET)**: The enterprise Control Plane for the factory CISO to manage the hardware fleet (`SynzPhantom.API` & `SynzPhantom.Portal`).
* **The Visualizer (Three.js / WebGL)**: 3D digital twin rendering of the factory floor, showing network traffic and physical wire-cuts in real-time.

---

## 🟢 Current Status — 2026-05-11

| Component | Status | Notes |
|-----------|--------|-------|
| QGAN Factory | ✅ Training Complete | Reached Epoch 70 on 22.8M samples. W-loss stabilized, 97.02% slot-match accuracy. |
| Compression Engine | ✅ Verified | Compressed Epoch 70 Critic. 333k -> 14k params (95.5% reduction), 0.06MB ONNX export. |
| Edge Interceptor | ✅ Verified | B2B Linux (iptables), B2C Windows Endpoint (native raw sockets), SOC2 encrypted models. |
| Phantom Console | ✅ Verified | C# WPF dashboard, ONNX inference API, demo mode live |
| B2B API Server | ✅ Verified | REST API + SQLite persistence + multi-tenancy + alert engine |

### Next Actions
1. **[API & Portal]** Launch the backend API (`SynzPhantom.API`) and verify SQLite migrations.
2. **[Portal]** Launch the Blazor analyst portal (`SynzPhantom.Portal`) and verify SOC views.
3. **[Edge Interceptor]** Compile the C++ edge interceptor and test the new `SoftwareKillSwitch`.
4. **[Integration]** Run the Edge Interceptor with the exported ONNX model and have it stream live telemetry to the C# API.

---


## Changelog

### feat: EXE Sanitization (Overlay Stripping) & Sensor Type Database Schema
**Date**: 2026-05-27

- **EXE Sanitization (CDR)**: Implemented `ExeSanitizer` in the `synz_prism` codebase. Parses Windows MZ/PE file structures, computes the precise end of mapped section data and digital signature tables, and truncates trailing byte overlays (where payloads hide). Tested and verified bit-per-bit identity on original binary after stripping appended dummy overlays.
- **Product Setup Naming & Sensor Types**: Added `SensorType` enum (`SynzIntercept` / `SynzPrism`) to the `Synz_Phantom` core database and mapped it in `ApiModels` DTOs and `SensorsController` to differentiate between enterprise hardware devices and consumer software agents.
- **Fleet UI Badges**: Integrated type markers into the Blazor `/sensors` fleet page to visually group nodes into `Synz Intercept (B2B)` and `Synz Prism (B2C)`.

### feat: Windows B2C Packet Capture & SOC2 Encryption
**Date**: 2026-05-14

Upgraded the Edge Interceptor for B2C consumer readiness and enterprise SOC2 compliance:
- **SOC2 Data-at-Rest Encryption**: Replaced plaintext ONNX models with AES-256 CTR encryption (`.onnx.enc`).
- **In-Memory Decryption**: Integrated `tiny-AES-c` into the C++ orchestrator to securely decrypt the model directly into RAM before ONNX initialization, ensuring weights never touch the disk in plaintext.
- **Native Windows Packet Capture**: Implemented `WindowsPacketReader` using WinSock2 `SIO_RCVALL` for promiscuous raw IPv4 capture, bypassing the need for third-party drivers (like Npcap) in B2C deployments.
- **Build System**: Automatically conditionally instantiates the correct packet reader based on OS.

### feat: B2B Platform Layer — REST API + Persistence + Alerts + Multi-Tenancy
**Date**: 2026-05-11

Transformed the single-machine WPF dashboard into a B2B-ready platform:
- **Identity & Multi-Tenancy** — Tenant orgs, users with RBAC (Admin/Analyst/ReadOnly), scoped API keys with SHA-256 hashing, immutable audit log
- **Persistence** — EF Core SQLite with 8 tables, global query filters for tenant isolation (Tenant A can never see Tenant B's data)
- **REST API** — ASP.NET Core Web API with dual auth (JWT + API key), 6 controllers (Auth, Telemetry, Events, Sensors, Alerts, Admin, Reports), Swagger/OpenAPI docs
- **Alert Engine** — 4 channels (Discord, Webhook/SOAR, Syslog CEF for SIEM, Email), deduplication, cooldown, rule-based filtering by threat level and slot type
- **Auto-seeding** — Default tenant "Synz Labs" + admin user created on first run
- **Build verified**: `dotnet build` — 0 errors across all 4 projects

### feat: Phantom Console — C# API + WPF Dashboard (Codebase 4)
**Date**: 2026-05-08

Built the complete C# visualization and API layer:
- **SynzPhantom.Core** — .NET 9.0 class library: ONNX Runtime inference engine, 384-dim telemetry data contracts, 16-slot diagnostic decoder, training CSV parser with FileSystemWatcher live reload, simulated packet feed (70/20/10 benign/suspicious/hostile distribution)
- **SynzPhantom.Dashboard** — WPF desktop app: dark cybersecurity theme (deep navy + cyan phantom glow), 4-view sidebar navigation (Live Monitor, Training Curves, Diagnostics, Model Info), real-time anomaly score gauge, rolling score timeline, virtualized event log DataGrid, 16-slot bar chart breakdown, active protocol/exploit panels, ONNX model metadata display
- **Demo mode**: Runs without ONNX model using simulated telemetry + feature-magnitude-based scoring — fully functional for presentations
- **ONNX integration**: PhantomInferenceEngine wraps Microsoft.ML.OnnxRuntime, accepts `float[1,384]` input, outputs dual-head (anomaly_score + 16 diagnostic logits), thread-safe via session locking
- **Data contracts**: TelemetryEvent mirrors C++ struct (common.h), AnomalyResult includes threat level classification (Normal→Critical), DiagnosticSlot maps all 16 binary label slots from the QGAN Factory
- **Build verified**: `dotnet build` — 0 errors, `dotnet run` — WPF window launches and streams live simulated telemetry

### feat: QGAN Model Factory (Codebase 1)
**Date**: 2026-05-07

Built the entire QGAN Factory codebase:
- Ported QuantumLayer + HybridLayer from QINR_Crystal.py (6-qubit PQC, unchanged)
- Adapted SplitHeadGenerator: cell_head(6) + atom_head(84) → network_head(256) + cpu_head(128)
- Created PhantomQHead: 16-dim binary slots (8 protocol including Modbus, 8 anomaly categories)
- Ported WGAN-GP training loop from train_crystal.py with all dynamics preserved
- Built CICIDS2017/UNSW-NB15 CSV loader + dummy synthetic data generator
- Created CLI entry point, hyperparameter config, Critic export script
- Built classical ablation baseline for quantum advantage proof

### feat: End-to-End Pipeline Verification
**Date**: 2026-05-07

Verified all three codebases natively on Windows:
- Fixed Blackwell sm_120 compatibility by enforcing Python 3.12 CUDA wheel
- Completed PyTorch training loop on dummy data (W-loss stabilized)
- Authored `visualize.py` (loss plotting) and `validate.py` (81.18% slot-match accuracy)
- Migrated TensorLy Compression Engine to use `FactorizedLinear` (`blocktt` factorization)
- Conducted param vs size sweep and successfully exported `synz_phantom.onnx` (0.02 MB)
- Upgraded C++ Edge Interceptor to ONNX Runtime v1.18.0 with wide-string `ORTCHAR_T` parsing
- Successfully executed end-to-end mock PacketReader pipeline through the ONNX inference engine

### feat: Temporal Blocks & AC-WGAN Critic Upgrade
**Date**: 2026-05-07

Upgraded from static feed-forward to a causal, sequence-aware diagnostic engine:
- **Temporal Blocks**: Replaced `nn.Linear` heads with `nn.Conv1d` (T=16 sliding windows)
- **Cross-Attention Bridge**: MultiheadAttention linking Network→CPU to trace payload→latency causally
- **AC-WGAN**: Absorbed `PhantomQHead` into Critic — now outputs `(anomaly_score, diagnostic_logits)`

### feat: Multi-Dataset Real-Data Pipeline
**Date**: 2026-05-08

Integrated 22.8M real cybersecurity samples into the training loop:
- Built `aggregator.py` — normalizes 3 datasets → 384-dim unified feature space, saves `.pt` shards
- Added `--master` flag to `train.py` — streams shards one-at-a-time to avoid OOM on large datasets
- Added `TrainingWatchdog` — detects NaN/Inf/explosion every batch, saves crash checkpoint + JSON report
- Fixed all type safety issues in `wgan_gp.py` (Optional types, initialized sentinels, None guards)
- Smoke-tested on full 22.8M dataset: W-loss=10.8 stable at batch 1800, no watchdog triggers

---

## Architecture Reference

> **For AI Summarization**: This section is the complete technical briefing for Synz Phantom. It covers what the system does, how data flows through it, the mathematical foundations, and why each design choice was made.

---

### What Synz Phantom Does

Synz Phantom is a **quantum-classical hybrid AI system** that detects zero-day cybersecurity threats by learning the deep statistical signature of both legitimate and malicious network traffic. It does **not** rely on known signatures or rule-lists. Instead, it trains a Wasserstein GAN on 22.8M real network flows — then deploys the trained Critic as a live anomaly scorer at the network edge, capable of flagging attack patterns it has never explicitly seen before.

---

### End-to-End Pipeline (3 Codebases)

```mermaid
flowchart LR
    subgraph A["① QGAN Factory (Python / CUDA)"]
        direction TB
        DS["Raw CSVs
CICIDS2017 · CIC-IDS2018 · UNSW-NB15
22.8M samples / 384 features"]
        AGG["aggregator.py
Normalize → 384-dim
Save .pt shards"]
        TRAIN["Temporal AC-WGAN
WGAN-GP Training Loop
n_critic=3 · λ_gp=10
Adam β=(0, 0.9)"]
        CKPT["checkpoint.pt
Generator + Critic weights"]
        DS --> AGG --> TRAIN --> CKPT
    end

    subgraph B["② Compression Engine (Python / TensorLy)"]
        direction TB
        LOAD["Load critic weights
from checkpoint.pt"]
        TT["Tensor Train Decomposition
TT-SVD via tltorch
rank=(16,16)
~91% param reduction"]
        ONNX["synz_phantom.onnx
< 50 MB edge model"]
        LOAD --> TT --> ONNX
    end

    subgraph C["③ Edge Interceptor (C++20 / ONNX Runtime)"]
        direction TB
        PKT["Live Packets
IPacketReader interface"]
        FEAT["Feature Extraction
384-dim telemetry vector"]
        INF["ONNX Runtime
Inference Engine"]
        KILL["IKillSwitch
Blocks connection
if anomaly_score > θ"]
        PKT --> FEAT --> INF --> KILL
    end

    CKPT -->|"export_discriminator.py"| LOAD
    ONNX -->|"Deploy to edge device"| PKT
```

---

### Component 1: Temporal AC-WGAN — Generator

The Generator synthesizes realistic fake threat telemetry conditioned on an attack label.

```mermaid
flowchart TD
    subgraph GEN["Temporal Split-Head Generator"]
        direction TB
        Z["z ~ N(0,I) in R^16
Latent noise vector"]
        COND["c in {0,1}^16
Condition label
8 protocol + 8 anomaly slots"]
        CAT["Concatenate
concat(z, c) in R^32"]
        QT["Quantum Trunk
HybridLayer x N
6-qubit PQC StronglyEntanglingLayers
Data re-uploading via RZ gates
Output: R^256"]
        RSH["Reshape
R^256 → R^(16x16)
T=16 time steps, 16 channels"]
        NH["Network Head
Causal Conv1d
16 → 32 → 16 channels
output: R^(16x16)"]
        CH["CPU Head
Causal Conv1d
16 → 16 → 8 channels
output: R^(16x8)"]
        XATT["Cross-Attention Bridge
Q = Network sequence
K, V = CPU sequence
Forces payload→latency causal link"]
        FLAT["Flatten and concat
16x16 + 16x8 = 384 dims"]
        OUT["x_fake in R^384
Fake Telemetry Sample"]
        Z --> CAT
        COND --> CAT
        CAT --> QT --> RSH
        RSH --> NH
        RSH --> CH
        NH -->|"Query"| XATT
        CH -->|"Key / Value"| XATT
        XATT --> FLAT
        CH --> FLAT
        FLAT --> OUT
    end
```

---

### Component 1: Temporal AC-WGAN — Critic

The Critic serves dual roles: **Wasserstein scorer** (is this real or fake?) AND **attack classifier** (what type of attack?).

```mermaid
flowchart TD
    subgraph CRIT["AC-WGAN Critic — Dual Output"]
        direction TB
        IN["x in R^384
Real or Fake Telemetry"]
        SPL["Split
Network slice: x[:256]
CPU slice: x[256:]"]
        RSH2["Reshape each slice
into T=16 sequences"]
        XATT2["Cross-Attention Bridge
same architecture as Generator
Net=Query, CPU=Key/Value"]
        FLAT2["Flatten → R^384"]
        FC1["Linear(384 → 512)
LeakyReLU(0.2)"]
        FC2["Linear(512 → 256)
LeakyReLU(0.2)"]
        VH["Validity Head
Linear(256 → 1)
anomaly_score in R
unbounded, no sigmoid"]
        DH["Diagnostic Head
Linear(256 → 16)
logits in R^16
8 protocol + 8 attack class"]
        IN --> SPL --> RSH2 --> XATT2 --> FLAT2 --> FC1 --> FC2
        FC2 --> VH
        FC2 --> DH
    end
```

---

### Component 2: Tensor Train Compression

The Critic's FC layers are decomposed using **Tensor Train SVD (TT-SVD)**. A weight matrix $W \in \mathbb{R}^{m \times n}$ is reshaped into a high-order tensor and approximated as a **train of low-rank cores**:

$$W \approx G^{(1)} \times_2 G^{(2)} \times_2 \cdots \times_2 G^{(d)}$$

where each core $G^{(k)} \in \mathbb{R}^{r_{k-1} \times n_k \times r_k}$ and $r_k$ are the **TT-ranks** (`(16, 16)` in our config).

**Result**: ~91% parameter reduction, >0.57 Pearson correlation retained, exported as 0.02 MB ONNX.

---

### The Mathematics

#### 1. Standard GAN Objective (what we evolved from)

$$\min_G \max_D \; \mathbb{E}_{x \sim p_r}[\log D(x)] + \mathbb{E}_{z \sim p_z}[\log(1 - D(G(z)))]$$

**Problem**: Unstable training, mode collapse, vanishing gradients when Discriminator is too strong.

#### 2. Wasserstein Distance (what WGAN uses instead)

The Earth Mover's Distance between the real distribution $p_r$ and generated distribution $p_g$:

$$W(p_r, p_g) = \sup_{\|f\|_L \leq 1} \; \mathbb{E}_{x \sim p_r}[f(x)] - \mathbb{E}_{\tilde{x} \sim p_g}[f(\tilde{x})]$$

The Critic $C$ approximates this by being constrained to be 1-Lipschitz:

$$\mathcal{L}_{WGAN} = \underbrace{\mathbb{E}_{x \sim p_r}[C(x)]}_{\text{real score}} - \underbrace{\mathbb{E}_{\tilde{x} \sim p_g}[C(\tilde{x})]}_{\text{fake score}}$$

- **Generator** minimizes: $\mathcal{L}_G = -\mathbb{E}_{\tilde{x}}[C(\tilde{x})]$
- **Critic** maximizes: $\mathcal{L}_C = \mathbb{E}_{\tilde{x}}[C(\tilde{x})] - \mathbb{E}_x[C(x)]$

#### 3. Gradient Penalty — WGAN-GP (Lipschitz enforcement)

Instead of weight clipping, we penalize the gradient norm of the Critic at **interpolated points** between real and fake samples:

$$\mathcal{L}_{GP} = \lambda \cdot \mathbb{E}_{\hat{x} \sim p_{\hat{x}}}\left[\left(\|\nabla_{\hat{x}} C(\hat{x})\|_2 - 1\right)^2\right]$$

where $\hat{x} = \epsilon x + (1-\epsilon)\tilde{x}$, $\;\epsilon \sim \text{Uniform}[0,1]$, and $\lambda = 10$.

**Total Critic loss**:

$$\mathcal{L}_{D}^{total} = \underbrace{\mathbb{E}_{\tilde{x}}[C(\tilde{x})] - \mathbb{E}_x[C(x)]}_{\text{Wasserstein term}} + \underbrace{\lambda \cdot \mathcal{L}_{GP}}_{\text{Lipschitz penalty}} + \underbrace{\mathcal{L}_{cls}^{real}}_{\text{AC classification on real data}}$$

#### 4. AC-WGAN Full Objective (our system)

The Critic outputs a scalar score **and** 16-dim class logits. Binary Cross-Entropy is applied to the logits against the slot label $c \in \{0,1\}^{16}$:

$$\mathcal{L}_{cls} = -\sum_{k=1}^{16} \left[ c_k \log \sigma(l_k) + (1-c_k)\log(1 - \sigma(l_k)) \right]$$

**Total Generator loss**:

$$\mathcal{L}_{G}^{total} = \underbrace{-\mathbb{E}_{\tilde{x}}[C(\tilde{x})]}_{\text{WGAN term}} + \underbrace{\mathcal{L}_{cls}^{fake}}_{\text{class matching}} + \underbrace{w_{net}(e) \cdot \text{MSE}(\tilde{x}_{:256},\, x_{:256})}_{\text{Network structure regularizer}}$$

where $w_{net}(e) = \min(1,\, e/30) \cdot \lambda_{net}$ is a warmup ramp (zero for first 30 epochs, so WGAN stabilizes before the structure penalty kicks in).

#### 5. Quantum Trunk — Parameterized Quantum Circuit (PQC)

The Generator's trunk passes the conditioned input through a **6-qubit PQC** before the classical heads:

- **Encoding**: Input angles embedded via $R_Z$ rotations with **data re-uploading** between spectrum layers
- **Ansatz**: `StronglyEntanglingLayers` with `CZ` imprimitive two-qubit gates
- **Output**: Expectation values $\langle Z_i \rangle$ for each qubit → classical linear projection → $\mathbb{R}^{256}$
- **Backprop**: Parameter-shift rule via PennyLane `default.qubit` (CUDA-accelerated)

The hybrid trunk maps: $[z \,\|\, c] \in \mathbb{R}^{32} \xrightarrow{\text{PQC + Linear}} \mathbb{R}^{256}$

---

### Label Encoding — 16-dim Binary Slot Vector

Multiple slots can be active simultaneously (e.g. `TCP=1, DoS=1` for a TCP SYN flood).

| Index | Slot | Type |
|-------|------|------|
| 0 | TCP | Protocol |
| 1 | UDP | Protocol |
| 2 | ICMP | Protocol |
| 3 | DNS | Protocol |
| 4 | HTTP | Protocol |
| 5 | HTTPS | Protocol |
| 6 | SSH | Protocol |
| **7** | **Modbus** | **OT/SCADA Protocol** |
| 8 | BufferOverflow | Exploit class |
| 9 | SQLi | Exploit class |
| 10 | DMA Attack | Exploit class |
| 11 | MemoryLeak / Botnet | Exploit class |
| 12 | ROP Chain / C2 | Exploit class |
| 13 | PrivEsc / Brute Force | Exploit class |
| 14 | DoS / DDoS | Exploit class |
| 15 | PortScan / Recon | Exploit class |

---

### Training Dataset Summary

| Dataset | Samples | Key Attacks Covered |
|---------|---------|---------------------|
| CICIDS2017 | ~2.8M | DoS, PortScan, Brute Force, Web Attack, Infiltration, Botnet |
| CSE-CIC-IDS2018 | ~16M | All above + HULK, GoldenEye, SlowHTTPTest, Heartbleed |
| UNSW-NB15 | ~2.5M | Fuzz, Analysis, Backdoor, DoS, Exploits, Generic, Recon, Shellcode, Worms |
| **Total** | **~22.8M** | **Comprehensive coverage across DoS, Web, PrivEsc, Recon, Malware** |

---

### Training Loop — Shard Streaming Data Pipeline

```mermaid
flowchart LR
    subgraph "Data Pipeline"
        direction TB
        CSV1["CICIDS2017 CSVs
~2.8M rows"] --> AGG
        CSV2["CIC-IDS2018 CSVs
~16M rows"] --> AGG
        CSV3["UNSW-NB15 CSVs
~2.5M rows"] --> AGG
        AGG["aggregator.py
Drop string cols
MinMaxScaler to 0-1
Pad/truncate to 384 dims
Map labels to 16-dim slots
Shuffle within shard"]
        AGG --> S1["synz_shard_cicids2017.pt"]
        AGG --> S2["synz_shard_cicids2018.pt"]
        AGG --> S3["synz_shard_unswnb15.pt"]
        AGG --> MAN["synz_master_dataset.pt
manifest only — lists shard paths"]
    end

    subgraph "Per-Epoch Training Loop"
        direction TB
        MAN --> LOAD["Load one shard to CPU RAM"]
        LOAD --> DL["DataLoader
batch_size=64, shuffle=True"]
        DL --> CSTEP["Critic Step x3
forward real + fake
WGAN + GP + cls_real loss
backprop critic only"]
        CSTEP --> GSTEP["Generator Step x1
forward fake
WGAN + cls_fake + MSE loss
backprop generator only"]
        GSTEP --> WD["Watchdog.check()
NaN · Inf · W explosion · G explosion"]
        WD --> DEL["del shard from RAM
load next shard"]
    end
```

### Training Watchdog

Every single batch is checked for training health. On failure it **immediately halts** and saves:

| File | Contents |
|------|----------|
| `CRASH/crash_report_epochX_batchY.json` | Epoch, batch, reason, all loss values |
| `CRASH/crash_checkpoint_epochX_batchY.pt` | Generator + Critic weights at failure point |

**Failure conditions monitored:**

| Condition | Threshold | Meaning |
|-----------|-----------|---------|
| NaN in any loss | any | Numerical instability, likely bad data batch |
| Inf in any loss | any | Gradient overflow |
| Wasserstein `\|W\| > 500` | 500.0 | Gradient penalty has collapsed |
| Generator loss `\|G\| > 1000` | 1000.0 | Generator diverged |

To resume after a crash:
```powershell
py -3.12 -m qgan_factory.train --master --n_epochs 200 --resume_checkpoint results_phantom/CRASH/crash_checkpoint_epochX_batchY.pt
```

---

## How to Run

```powershell
# 1. Aggregate datasets (only needed once — takes ~30-60 min)
py -3.12 -m qgan_factory.data.aggregator

# 2. Full production training on real data (leave running overnight)
py -3.12 -m qgan_factory.train --master --n_epochs 200 --batch_size 64 --save_interval 5

# 3. Quick smoke test with dummy data
py -3.12 -m qgan_factory.train --dummy --n_epochs 5

# 4. Compress and export the trained Critic to ONNX
py -3.12 export_discriminator.py
py -3.12 -m compression_engine.compress.tt_decompose

# 5. Run the C++ edge interceptor
cd edge_interceptor/build
cmake --build . --config Release
.\Release\synz_interceptor.exe ..\..\synz_phantom.onnx

# 6. Run the C# Phantom Console (WPF Dashboard)
cd phantom_console
dotnet build SynzPhantom.sln
dotnet run --project SynzPhantom.Dashboard

# 7. Run the B2B API Server (Swagger + REST endpoints)
cd phantom_console
dotnet run --project SynzPhantom.API
# Swagger UI: https://localhost:5001/swagger
# Default login: admin@synzlabs.io / phantom2026!
```

