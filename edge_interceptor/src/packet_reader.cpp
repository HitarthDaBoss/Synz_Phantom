/* ============================================================================
 * packet_reader.cpp — Network Packet Acquisition Implementation
 * ============================================================================
 *
 * SYNZ SECURITY — The Orchestrator (Implementation)
 *
 * Contains both the Mock and Production implementations of packet reading.
 * The production code uses libbpf to load the eBPF XDP program and poll
 * the BPF ring buffer for telemetry events from the kernel.
 *
 * ============================================================================ */

#include "packet_reader.h"
#include <iostream>
#include <chrono>
#include <random>
#include <cstring>    /* memset */

/* ===========================================================================
 * MOCK IMPLEMENTATION
 * ===========================================================================
 * Generates synthetic telemetry events at 2-second intervals for
 * development and testing. Every 5th event simulates an attack pattern
 * to test the kill switch trigger logic.
 * =========================================================================== */
#ifdef USE_MOCKS

bool MockPacketReader::Start(TelemetryCallback callback) {
    std::cout << "╔══════════════════════════════════════════════════╗" << std::endl;
    std::cout << "║  [MOCK] Packet Reader — Synthetic Mode          ║" << std::endl;
    std::cout << "║  Generating fake events every 2 seconds         ║" << std::endl;
    std::cout << "║  Every 5th event simulates an ATTACK pattern    ║" << std::endl;
    std::cout << "╚══════════════════════════════════════════════════╝" << std::endl;

    running_.store(true);

    /* Launch the event generator on a background thread.
     * We use std::thread instead of detach() so Stop() can join cleanly. */
    worker_ = std::thread([this, callback]() {
        std::mt19937 rng(42);  /* Fixed seed for reproducible testing */
        std::uniform_real_distribution<float> normal_dist(0.1f, 0.5f);
        std::uniform_real_distribution<float> attack_dist(0.7f, 1.0f);
        uint32_t event_count = 0;

        while (running_.load()) {
            std::this_thread::sleep_for(std::chrono::seconds(2));
            if (!running_.load()) break;

            TelemetryEvent event = {};
            event_count++;

            /* ---------------------------------------------------------------
             * Decide if this event is "normal" or an "attack"
             * ---------------------------------------------------------------
             * Every 5th event gets attack-like features (high values in the
             * feature slots that correspond to port scanning, DoS, etc.)
             * This lets us verify that the ONNX model scores attacks higher.
             * --------------------------------------------------------------- */
            bool is_attack = (event_count % 5 == 0);

            /* Simulate source/destination IPs */
            event.src_ip = is_attack ? 0xC0A80164 : 0xC0A80101; /* 192.168.1.100 or .1 */
            event.dst_ip = 0xC0A801FE;  /* 192.168.1.254 */
            event.src_port = is_attack ? 31337 : 443;
            event.dst_port = is_attack ? 80 : 443;
            event.protocol = 6; /* TCP */

            /* Set threat flags for attacks */
            event.threat_flags = is_attack ? 0x03 : 0x00; /* port scan + SYN flood */

            event.flow_packet_count = is_attack ? 500 : 10;
            event.flow_byte_count = is_attack ? 25000 : 5000;
            event.flow_duration_ns = 1000000000ULL; /* 1 second */
            event.timestamp_ns = std::chrono::steady_clock::now().time_since_epoch().count();

            /* Fill the 384-dimensional feature vector */
            for (size_t i = 0; i < TELEMETRY_DIM; ++i) {
                event.features[i] = is_attack ? attack_dist(rng) : normal_dist(rng);
            }

            /* Log the event */
            std::cout << "[MOCK] Event #" << event_count
                      << (is_attack ? " [ATTACK] " : " [NORMAL] ")
                      << "src=" << (event.src_ip & 0xFF) << "."
                      << ((event.src_ip >> 8) & 0xFF) << "."
                      << ((event.src_ip >> 16) & 0xFF) << "."
                      << ((event.src_ip >> 24) & 0xFF)
                      << ":" << event.src_port << std::endl;

            /* Fire the callback (inference + kill switch happen here) */
            callback(event);
        }
    });
    return true;
}

void MockPacketReader::Stop() {
    std::cout << "[MOCK] Stopping PacketReader..." << std::endl;
    running_.store(false);
    if (worker_.joinable()) {
        worker_.join();  /* Wait for the background thread to exit cleanly */
    }
    std::cout << "[MOCK] PacketReader stopped." << std::endl;
}

/* ===========================================================================
 * PRODUCTION IMPLEMENTATION (libbpf)
 * ===========================================================================
 *
 * This is the real packet reader that runs on the Synz Intercept appliance.
 * It loads the compiled eBPF XDP object into the Linux kernel, attaches it
 * to a network interface, and polls the ring buffer for telemetry events.
 *
 * DATA FLOW:
 *   1. Load synz_xdp.o into the kernel (bpf_object__open_file)
 *   2. Attach to eth0's XDP hook (bpf_xdp_attach)
 *   3. Find the "telemetry_ringbuf" BPF map (bpf_object__find_map_by_name)
 *   4. Create a ring_buffer consumer (ring_buffer__new)
 *   5. Poll in a loop: when an event arrives, convert fixed-point → float,
 *      build a TelemetryEvent, and invoke the callback
 *
 * =========================================================================== */
#else

#ifdef __linux__
#include <bpf/libbpf.h>
#include <bpf/bpf.h>
#include <net/if.h>     /* if_nametoindex() */
#include <arpa/inet.h>  /* ntohl, ntohs */
#endif

/* Include the shared eBPF header for struct synz_telemetry_event */
#include "../ebpf/synz_xdp.h"

/* ---------------------------------------------------------------------------
 * BpfImpl — PIMPL for libbpf resources
 * --------------------------------------------------------------------------- */
class PacketReader::BpfImpl {
public:
#ifdef __linux__
    struct bpf_object *obj = nullptr;         /* Handle to the loaded BPF object  */
    struct ring_buffer *ringbuf = nullptr;    /* Ring buffer consumer handle      */
    int prog_fd = -1;                         /* File descriptor of the XDP prog */
    int ifindex = 0;                          /* Network interface index         */
#endif
};

/* ---------------------------------------------------------------------------
 * Constructor
 * --------------------------------------------------------------------------- */
PacketReader::PacketReader(const std::string& bpf_obj_path,
                           const std::string& iface_name)
    : bpf_obj_path_(bpf_obj_path)
    , iface_name_(iface_name)
    , bpf_impl_(new BpfImpl())
{
    std::cout << "[BPF] PacketReader initialized:" << std::endl;
    std::cout << "      Object: " << bpf_obj_path_ << std::endl;
    std::cout << "      Interface: " << iface_name_ << std::endl;
}

PacketReader::~PacketReader() {
    if (running_.load()) Stop();
    delete bpf_impl_;
}

/* ---------------------------------------------------------------------------
 * Ring Buffer Event Handler (static callback for libbpf)
 * ---------------------------------------------------------------------------
 * This function is called by ring_buffer__poll() every time a new
 * synz_telemetry_event appears in the BPF ring buffer.
 *
 * PARAMETERS:
 *   ctx  — Our TelemetryCallback, passed as a void* opaque context
 *   data — Pointer to the raw synz_telemetry_event in the ring buffer
 *   size — Size of the event data (should match sizeof(synz_telemetry_event))
 *
 * WHAT WE DO HERE:
 *   1. Cast the raw data to synz_telemetry_event
 *   2. Convert the fixed-point Q16.16 network features to float
 *   3. Build a C++ TelemetryEvent struct
 *   4. Invoke the user's callback (which runs inference + kill switch)
 *
 * RETURN:
 *   0 = continue polling, negative = stop polling
 * --------------------------------------------------------------------------- */
#ifdef __linux__
static int handle_ringbuf_event(void *ctx, void *data, size_t size) {
    /* Validate the event size */
    if (size < sizeof(struct synz_telemetry_event)) {
        std::cerr << "[BPF] WARNING: Received undersized event (" << size
                  << " bytes, expected " << sizeof(struct synz_telemetry_event)
                  << ")" << std::endl;
        return 0; /* Skip this event but keep polling */
    }

    /* Cast the raw ring buffer data to our shared struct */
    const struct synz_telemetry_event *raw =
        static_cast<const struct synz_telemetry_event*>(data);

    /* Build the C++ TelemetryEvent */
    TelemetryEvent event = {};

    /* Copy flow identification (convert from network byte order) */
    event.src_ip          = raw->src_ip;   /* Keep in network order for now */
    event.dst_ip          = raw->dst_ip;
    event.src_port        = raw->src_port;
    event.dst_port        = raw->dst_port;
    event.protocol        = raw->protocol;
    event.threat_flags    = raw->threat_flags;

    /* Copy flow statistics */
    event.flow_packet_count = raw->flow_packet_count;
    event.flow_byte_count   = raw->flow_byte_count;
    event.flow_duration_ns  = raw->flow_duration_ns;
    event.timestamp_ns      = raw->timestamp_ns;

    /* -----------------------------------------------------------------------
     * Convert fixed-point Q16.16 features to floating-point
     * -----------------------------------------------------------------------
     * The eBPF program stores features as (real_value * 65536) because
     * eBPF doesn't support floating-point. We convert back here.
     *
     * These 32 kernel-extracted features go into slots [0..31] of the
     * 384-dimensional feature vector. Slots [32..255] will be filled
     * later with user-space computed features (entropy, n-grams, etc.),
     * and slots [256..383] come from the Host Telemetry Agent (PMU data).
     * ----------------------------------------------------------------------- */
    for (int i = 0; i < SYNZ_NET_FEATURES; ++i) {
        event.features[i] = static_cast<float>(raw->net_features_fixed[i]) / 65536.0f;

        /* Clamp to [0.0, 1.0] range (safety check against overflow) */
        if (event.features[i] > 1.0f) event.features[i] = 1.0f;
        if (event.features[i] < 0.0f) event.features[i] = 0.0f;
    }

    /* Zero-fill the remaining feature slots (will be populated later by
     * user-space feature engineering and the Host Telemetry Agent) */
    for (size_t i = SYNZ_NET_FEATURES; i < TELEMETRY_DIM; ++i) {
        event.features[i] = 0.0f;
    }

    /* Invoke the user's callback (inference + kill switch) */
    auto* callback = static_cast<TelemetryCallback*>(ctx);
    (*callback)(event);

    return 0; /* Continue polling */
}
#endif

/* ---------------------------------------------------------------------------
 * Start() — Load eBPF, attach to XDP, and begin polling
 * --------------------------------------------------------------------------- */
bool PacketReader::Start(TelemetryCallback callback) {
#ifdef __linux__
    std::cout << "[BPF] Loading eBPF object: " << bpf_obj_path_ << std::endl;

    /* Step 1: Open the compiled eBPF object file */
    bpf_impl_->obj = bpf_object__open_file(bpf_obj_path_.c_str(), nullptr);
    if (!bpf_impl_->obj) {
        std::cerr << "[BPF] ERROR: Failed to open " << bpf_obj_path_ << std::endl;
        return false;
    }

    /* Step 2: Load the eBPF program into the kernel.
     * This is where the kernel verifier checks our code. If the eBPF
     * program has unbounded loops, out-of-bounds accesses, or other
     * violations, this call will fail. */
    if (bpf_object__load(bpf_impl_->obj)) {
        std::cerr << "[BPF] ERROR: Kernel verifier rejected the eBPF program."
                  << std::endl;
        bpf_object__close(bpf_impl_->obj);
        bpf_impl_->obj = nullptr;
        return false;
    }
    std::cout << "[BPF] ✅ eBPF program loaded — verifier passed." << std::endl;

    /* Step 3: Find the XDP program section */
    struct bpf_program *prog = bpf_object__find_program_by_name(
        bpf_impl_->obj, "synz_xdp_intercept");
    if (!prog) {
        std::cerr << "[BPF] ERROR: XDP program 'synz_xdp_intercept' not found."
                  << std::endl;
        return false;
    }
    bpf_impl_->prog_fd = bpf_program__fd(prog);

    /* Step 4: Resolve the network interface index */
    bpf_impl_->ifindex = if_nametoindex(iface_name_.c_str());
    if (!bpf_impl_->ifindex) {
        std::cerr << "[BPF] ERROR: Interface '" << iface_name_
                  << "' not found." << std::endl;
        return false;
    }

    /* Step 5: Attach the XDP program to the network interface.
     * XDP_FLAGS_SKB_MODE = generic mode (works on all NICs).
     * For maximum performance on supported NICs, use XDP_FLAGS_DRV_MODE. */
    if (bpf_xdp_attach(bpf_impl_->ifindex, bpf_impl_->prog_fd,
                        0 /* XDP_FLAGS_SKB_MODE */, nullptr)) {
        std::cerr << "[BPF] ERROR: Failed to attach XDP to "
                  << iface_name_ << std::endl;
        return false;
    }
    std::cout << "[BPF] ✅ XDP attached to " << iface_name_
              << " (ifindex=" << bpf_impl_->ifindex << ")" << std::endl;

    /* Step 6: Find the ring buffer map */
    struct bpf_map *map = bpf_object__find_map_by_name(
        bpf_impl_->obj, SYNZ_RINGBUF_MAP_NAME);
    if (!map) {
        std::cerr << "[BPF] ERROR: Ring buffer map '"
                  << SYNZ_RINGBUF_MAP_NAME << "' not found." << std::endl;
        return false;
    }

    /* Step 7: Create the ring buffer consumer.
     * We pass the callback as the context pointer so the static
     * handle_ringbuf_event function can invoke it. */
    auto* cb_ptr = new TelemetryCallback(callback);
    bpf_impl_->ringbuf = ring_buffer__new(
        bpf_map__fd(map), handle_ringbuf_event, cb_ptr, nullptr);
    if (!bpf_impl_->ringbuf) {
        std::cerr << "[BPF] ERROR: Failed to create ring buffer consumer."
                  << std::endl;
        delete cb_ptr;
        return false;
    }

    std::cout << "[BPF] ✅ Ring buffer consumer ready. Polling for events..."
              << std::endl;

    /* Step 8: Start the polling loop on a background thread */
    running_.store(true);
    worker_ = std::thread([this]() {
        while (running_.load()) {
            /* Poll with 100ms timeout. This means we check running_ every
             * 100ms, giving us a clean shutdown path via Stop(). */
            ring_buffer__poll(bpf_impl_->ringbuf, 100 /* timeout_ms */);
        }
    });
    return true;

#else
    std::cout << "[BPF] WARNING: Not on Linux — cannot load eBPF." << std::endl;
    std::cout << "[BPF] Falling back to no-op mode." << std::endl;
    return false;
#endif
}

/* ---------------------------------------------------------------------------
 * Stop() — Detach XDP, close BPF, and join the polling thread
 * --------------------------------------------------------------------------- */
void PacketReader::Stop() {
    std::cout << "[BPF] Stopping PacketReader..." << std::endl;
    running_.store(false);

    if (worker_.joinable())
        worker_.join();

#ifdef __linux__
    /* Detach XDP from the network interface */
    if (bpf_impl_->ifindex > 0) {
        bpf_xdp_detach(bpf_impl_->ifindex, 0, nullptr);
        std::cout << "[BPF] XDP detached from " << iface_name_ << std::endl;
    }

    /* Free the ring buffer consumer */
    if (bpf_impl_->ringbuf)
        ring_buffer__free(bpf_impl_->ringbuf);

    /* Close the BPF object (releases all maps, programs, etc.) */
    if (bpf_impl_->obj)
        bpf_object__close(bpf_impl_->obj);
#endif

    std::cout << "[BPF] PacketReader stopped and cleaned up." << std::endl;
}

#endif /* USE_MOCKS */
