/* ============================================================================
 * common.h — Shared C++ Data Structures for Synz Phantom Edge Interceptor
 * ============================================================================
 *
 * SYNZ SECURITY — User-Space Common Types
 *
 * PURPOSE:
 *   Defines the C++ data structures used throughout the user-space
 *   orchestrator. The key struct here is TelemetryEvent, which is the
 *   C++ representation of the data that flows through the system:
 *
 *     eBPF (kernel) → Ring Buffer → C++ TelemetryEvent → ONNX Inference
 *
 *   The PacketReader is responsible for converting the raw eBPF
 *   synz_telemetry_event (fixed-point, packed) into this clean C++
 *   struct (floating-point, standard layout).
 *
 * TELEMETRY VECTOR LAYOUT (384 dimensions):
 *   [0..255]   = Network flow features (extracted from packets)
 *                - [0..31]  come from eBPF (Ring -1 kernel extraction)
 *                - [32..255] computed in user-space (entropy, n-grams, etc.)
 *   [256..383] = CPU telemetry from Host Telemetry Agent (PMU counters)
 *                - Received via UDP from the factory server's probe agent
 *                - L1/L2 cache miss rates, branch mispredictions, IPC, etc.
 *
 * ============================================================================ */

#pragma once
#include <vector>
#include <cstdint>
#include <string>

/* ---------------------------------------------------------------------------
 * TELEMETRY_DIM — Total feature vector dimensionality
 * ---------------------------------------------------------------------------
 * This number MUST match the ONNX model's input shape.
 * The model was trained on 384-dimensional vectors in qgan_factory/:
 *   - 256 network flow stats
 *   - 128 CPU telemetry values
 *
 * If you change this, you must retrain the model.
 * --------------------------------------------------------------------------- */
constexpr size_t TELEMETRY_DIM = 384;

/* ---------------------------------------------------------------------------
 * NUM_DIAGNOSTIC_SLOTS — Number of threat classification outputs
 * ---------------------------------------------------------------------------
 * The ONNX model's second output head produces 16 logits, each
 * corresponding to a specific threat category:
 *   Slot 0: TCP anomaly     Slot 8:  DNS tunneling
 *   Slot 1: UDP anomaly     Slot 9:  ARP spoofing
 *   Slot 2: ICMP anomaly    Slot 10: SSL/TLS anomaly
 *   Slot 3: DoS pattern     Slot 11: SMB exploit
 *   Slot 4: Port scan       Slot 12: RDP brute force
 *   Slot 5: SQL injection   Slot 13: Modbus/OT protocol
 *   Slot 6: XSS attempt     Slot 14: Lateral movement
 *   Slot 7: C2 beacon       Slot 15: Data exfiltration
 * --------------------------------------------------------------------------- */
constexpr size_t NUM_DIAGNOSTIC_SLOTS = 16;

/* ===========================================================================
 * struct TelemetryEvent — The Core Data Object
 * ===========================================================================
 *
 * This is the canonical representation of a network event as it moves
 * through the user-space pipeline:
 *
 *   PacketReader (from eBPF ring buffer)
 *       ↓
 *   TelemetryEvent
 *       ↓
 *   InferenceEngine.PredictAnomalyScore()
 *       ↓
 *   anomaly_score + diagnostic_logits[16]
 *       ↓
 *   KillSwitch.Activate() (if score > threshold)
 *       ↓
 *   HTTP POST to Synz Core API (async, non-blocking)
 *
 * =========================================================================== */
struct TelemetryEvent {
    /* --- Flow identification --- */
    uint32_t src_ip;          /* Source IPv4 address (network byte order)     */
    uint32_t dst_ip;          /* Destination IPv4 address                     */
    uint16_t src_port;        /* Source port                                   */
    uint16_t dst_port;        /* Destination port                              */
    uint8_t  protocol;        /* IP protocol (6=TCP, 17=UDP)                  */

    /* --- eBPF pre-screening flags --- */
    uint8_t  threat_flags;    /* Bitfield from eBPF:
                               *   bit 0: suspected port scan
                               *   bit 1: SYN flood pattern
                               *   bit 2: unusual TTL
                               *   bit 3: fragmented payload                  */

    /* --- Flow statistics --- */
    uint32_t flow_packet_count;  /* Packets observed in this flow             */
    uint32_t flow_byte_count;    /* Bytes observed in this flow               */
    uint64_t flow_duration_ns;   /* Flow duration in nanoseconds              */
    uint64_t timestamp_ns;       /* Kernel monotonic timestamp                */

    /* --- The Feature Vector (input to ONNX model) --- */
    float features[TELEMETRY_DIM]; /* Normalized 0.0 - 1.0
                                    * [0..255]   = network features
                                    * [256..383] = CPU telemetry (PMU)         */
};

/* ===========================================================================
 * struct InferenceResult — Output of the ONNX AI Model
 * ===========================================================================
 *
 * After the InferenceEngine processes a TelemetryEvent, it returns this
 * struct containing both the overall anomaly score AND the 16-slot
 * diagnostic breakdown. This dual-head output is what makes Synz unique:
 * we don't just say "this is bad" — we say "this is a DoS attack targeting
 * the Modbus protocol with lateral movement characteristics."
 * =========================================================================== */
struct InferenceResult {
    float anomaly_score;                          /* Wasserstein distance (0.0 = normal, 1.0 = lethal) */
    float diagnostic_logits[NUM_DIAGNOSTIC_SLOTS]; /* Per-category threat scores                       */
    float inference_latency_us;                    /* Measured latency in microseconds                 */
};
