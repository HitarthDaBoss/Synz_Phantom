# Synz Phantom — Development Log

## 2026-05-07 — Project Kickoff

### Decisions Finalized
- Architecture adapted from QINR-QGAN-Crystal Split-Head Hybridren
- Head dimensions: Network=256, CPU=128 (total 384, 1D tabular)
- QHead: 16-dim binary slots (8 protocol + 8 anomaly)
- Dataset: CICIDS2017 / UNSW-NB15 → then custom synthetic
- Classical ablation: mandatory (ships alongside quantum model)
- Qubit count: 6 (crystal default, faster iteration)
- Terminology: "Critic" in code (WGAN-GP correct)

### Architecture Mapping
The crystal domain Split-Head maps cleanly to cybersecurity:
- `cell_head` (6 params, cell geometry) → `network_head` (256 dims, flow statistics)
- `atom_head` (84 params, atom positions) → `cpu_head` (128 dims, latency vectors)
- Same architectural prior prevents mode collapse across domains

### Build Started
- Phase 0: README, DEVLOG, .gitignore
- Phase 1: QGAN Factory — porting QuantumLayer, HybridLayer, building adapted generator

---

## 2026-05-07 — Codebase 1 Complete (QGAN Factory)

### Files Built (19 files)

**Models:**
- `quantum_layers.py` — Direct port of QuantumLayer + HybridLayer from QINR_Crystal.py. 6-qubit StronglyEntanglingLayers with CZ imprimitive, data re-uploading via RZ, backprop diff method.
- `phantom_generator.py` — PQWGAN_CC_Phantom container + SplitHeadGenerator (trunk → network_head(256) + cpu_head(128) = 384) + ClassicalCritic (400 → 512 → 256 → 1).
- `qhead.py` — PhantomQHead with 16-dim binary slots. Protocol (TCP/UDP/ICMP/DNS/HTTP/HTTPS/SSH/Modbus) + Anomaly (BufferOverflow/SQLi/DMA/MemLeak/ROP/PrivEsc/DoS/PortScan). BCE slot + CE count losses.
- `classical_ablation.py` — Drop-in classical baseline. ClassicalTrunkLayer replaces HybridLayer (2-layer MLP instead of quantum circuit). Same split-head structure for fair comparison.

**Training:**
- `wgan_gp.py` — Full training loop ported from train_crystal.py. Supports both quantum and --classical mode. n_critic=3, lambda_gp=10, network MSE warmup, plateau detection, LR decay, CSV loss logging.
- `losses.py` — compute_gradient_penalty() for WGAN-GP 1-Lipschitz enforcement.

**Data:**
- `loaders.py` — CICIDS2017/UNSW-NB15 CSV loader with MinMaxScaler, feature padding/truncation to 384-dim, and label-to-slot mapping.
- `synthesize_baseline.py` — Dummy data generator for pipeline testing (2000 samples, sparse binary labels).

**CLI/Config:**
- `train.py` — argparse CLI mirroring train_crystal.py defaults
- `export_discriminator.py` — Extract Critic weights for compression pipeline
- `default.yaml` — All hyperparameters documented
- `requirements.txt` — PyTorch, PennyLane, scikit-learn, pandas, etc.

### Key Design Notes
- ClassicalCritic is embedded in phantom_generator.py (not a separate critic.py) — matches the crystal pattern where PQWGAN_CC_Crystal holds both models
- Gradient penalty adapted for flat conditioned vectors (data + labels concatenated), not 4D image tensors like the original WGAN-GP paper
- QHead q_real_loss uses 0.001 coefficient in D loss, q_fake_loss uses 0.01 coefficient in G loss — matching crystal's relative scaling
