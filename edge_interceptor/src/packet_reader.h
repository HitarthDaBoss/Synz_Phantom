/* ============================================================================
 * packet_reader.h — Network Packet Acquisition Interface
 * ============================================================================
 *
 * SYNZ SECURITY — The Orchestrator (Interface Layer)
 *
 * PURPOSE:
 *   Defines the interface for acquiring network packet telemetry and
 *   delivering it to the inference engine via a callback function.
 *
 * TWO IMPLEMENTATIONS:
 *
 *   1. MockPacketReader (USE_MOCKS)
 *      Generates synthetic telemetry events for development and testing
 *      on Windows/Mac. Simulates both normal traffic and attack patterns
 *      to verify the full pipeline without needing a Linux kernel.
 *
 *   2. PacketReader (production)
 *      Uses libbpf to:
 *        a) Load the compiled eBPF XDP object (synz_xdp.o) into the kernel
 *        b) Attach it to the specified network interface (e.g., eth0)
 *        c) Poll the BPF ring buffer for telemetry events
 *        d) Convert the eBPF fixed-point features to C++ floating-point
 *        e) Fire the callback with a fully-formed TelemetryEvent
 *
 * CALLBACK PATTERN:
 *   The caller provides a TelemetryCallback function. Every time a packet
 *   event arrives (from eBPF or from the mock generator), the callback
 *   is invoked with a const reference to the TelemetryEvent. The callback
 *   is responsible for running inference and triggering the kill switch.
 *
 *   This decoupling allows us to test the inference + kill switch pipeline
 *   independently from the packet acquisition layer.
 *
 * ============================================================================ */

#pragma once
#include "common.h"
#include <functional>
#include <atomic>
#include <thread>
#include <string>

/* ---------------------------------------------------------------------------
 * TelemetryCallback — Function signature for event delivery
 * ---------------------------------------------------------------------------
 * Called by the PacketReader every time a new telemetry event is ready.
 * The callback receives a const reference to avoid copying the 384-float
 * feature vector (which is 1.5KB per event).
 * --------------------------------------------------------------------------- */
using TelemetryCallback = std::function<void(const TelemetryEvent&)>;

/* ===========================================================================
 * Interface: IPacketReader
 * =========================================================================== */
class IPacketReader {
public:
    virtual ~IPacketReader() = default;

    /* Start() — Begin capturing packets and delivering events.
     *
     * PARAMETERS:
     *   callback — Function to invoke for each telemetry event.
     *              The callback may be invoked from a background thread.
     *
     * THREADING:
     *   Start() spawns a background thread for event polling and returns
     *   immediately. The callback will be invoked from that background thread.
     *   The caller must ensure the callback is thread-safe. */
    virtual void Start(TelemetryCallback callback) = 0;

    /* Stop() — Gracefully shut down packet capture.
     *
     * Blocks until the polling thread has exited and all resources
     * (BPF programs, maps, ring buffers) are released. After Stop()
     * returns, no more callbacks will be invoked. */
    virtual void Stop() = 0;
};

/* ===========================================================================
 * MockPacketReader — Synthetic Event Generator (Development)
 * ===========================================================================
 * Generates fake TelemetryEvents at a configurable rate to test the
 * inference and kill switch pipeline without needing Linux or eBPF.
 *
 * ATTACK SIMULATION:
 *   Every N events, the mock generates an "attack" event with features
 *   that should trigger a high anomaly score from the ONNX model:
 *   - Abnormally high SYN ratio (port scan pattern)
 *   - Very short inter-arrival times (flood pattern)
 *   - Unusual packet sizes (exfiltration pattern)
 * =========================================================================== */
#ifdef USE_MOCKS
class MockPacketReader : public IPacketReader {
public:
    void Start(TelemetryCallback callback) override;
    void Stop() override;
private:
    std::atomic<bool> running_{false};
    std::thread worker_;
};

/* ===========================================================================
 * PacketReader — Production eBPF/XDP Ring Buffer Consumer
 * ===========================================================================
 * Loads the compiled eBPF XDP program (synz_xdp.o) into the kernel,
 * attaches it to the specified network interface, and continuously
 * polls the BPF ring buffer for telemetry events.
 *
 * DATA FLOW:
 *   NIC hardware → XDP hook (synz_xdp.c in kernel)
 *       → BPF Ring Buffer (kernel memory)
 *       → ring_buffer__poll() (this code, user-space)
 *       → Convert fixed-point Q16.16 → float
 *       → Fill TelemetryEvent.features[0..31]
 *       → TelemetryCallback invoked
 *
 * REQUIREMENTS:
 *   - Linux kernel 5.8+ (for BPF ring buffer support)
 *   - Root privileges (for XDP attachment)
 *   - Compiled eBPF object at the specified path
 *   - libbpf-dev installed
 * =========================================================================== */
#else
class PacketReader : public IPacketReader {
public:
    /* Construct with the path to the compiled eBPF object and the
     * network interface name to attach to.
     *
     * PARAMETERS:
     *   bpf_obj_path — Path to synz_xdp.o (default: ../ebpf/synz_xdp.o)
     *   iface_name   — Network interface (default: eth0) */
    PacketReader(const std::string& bpf_obj_path = "../ebpf/synz_xdp.o",
                 const std::string& iface_name = "eth0");
    ~PacketReader() override;

    void Start(TelemetryCallback callback) override;
    void Stop() override;

private:
    std::string bpf_obj_path_;   /* Path to the compiled eBPF object          */
    std::string iface_name_;     /* Network interface name (e.g., "eth0")     */
    std::atomic<bool> running_{false};
    std::thread worker_;

    /* Opaque pointer to libbpf resources (PIMPL) */
    class BpfImpl;
    BpfImpl* bpf_impl_;
};
#endif
