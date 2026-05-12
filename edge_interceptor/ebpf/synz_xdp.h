/* ============================================================================
 * synz_xdp.h — Shared Data Structures Between eBPF (Kernel) and C++ (User-Space)
 * ============================================================================
 *
 * SYNZ SECURITY — Ring -1 eBPF/XDP Packet Interceptor
 *
 * PURPOSE:
 *   This header defines the data structures that are shared between two
 *   completely different execution environments:
 *
 *   1. The eBPF XDP program (synz_xdp.c) — runs inside the Linux kernel's
 *      NIC driver at "Ring -1", before the network stack even sees the packet.
 *      Written in restricted C. Compiled with `clang -target bpf`.
 *
 *   2. The C++ user-space orchestrator (packet_reader.cpp) — polls the eBPF
 *      ring buffer, formats the extracted features into a tensor, and feeds
 *      them to the ONNX inference engine.
 *
 * WHY SHARED?
 *   Both sides must agree on the exact byte layout of the struct that travels
 *   through the BPF ring buffer. If user-space reads 4 bytes where the kernel
 *   wrote 2, we get garbage data and the AI model makes wrong decisions.
 *   This header is the single source of truth.
 *
 * CONSTRAINTS:
 *   - Must use fixed-width types (__u32, __u16, etc.) for eBPF compatibility.
 *   - Must NOT use any C++ features (classes, templates, STL) — this file
 *     is included by both a C compiler (clang -target bpf) and a C++ compiler.
 *   - The struct must be packed/aligned to avoid padding differences between
 *     architectures (ARM vs x86).
 *
 * ============================================================================ */

#ifndef SYNZ_XDP_H
#define SYNZ_XDP_H

/* ---------------------------------------------------------------------------
 * Ring Buffer Map Name
 * ---------------------------------------------------------------------------
 * This must match exactly between the eBPF SEC(".maps") definition and the
 * user-space libbpf lookup. If they don't match, bpf_object__find_map_by_name()
 * will return NULL and we get no data.
 * --------------------------------------------------------------------------- */
#define SYNZ_RINGBUF_MAP_NAME "telemetry_ringbuf"

/* ---------------------------------------------------------------------------
 * Connection Tracking Map Name
 * ---------------------------------------------------------------------------
 * The LRU hash map used inside the eBPF program to track TCP connection states
 * across fragmented packets. User-space doesn't read this directly — it's
 * internal to the kernel-side logic — but we define the name here for
 * consistency.
 * --------------------------------------------------------------------------- */
#define SYNZ_CONNTRACK_MAP_NAME "conntrack_map"

/* ---------------------------------------------------------------------------
 * Ring Buffer Size (256 KB)
 * ---------------------------------------------------------------------------
 * This controls how much kernel memory is reserved for the ring buffer.
 * - Too small: events get dropped under high traffic (> 1Gbps).
 * - Too large: wastes kernel memory on embedded SoMs with limited RAM.
 * - 256KB is tuned for ~2000 events before user-space must drain.
 * --------------------------------------------------------------------------- */
#define SYNZ_RINGBUF_SIZE (256 * 1024)

/* ---------------------------------------------------------------------------
 * Maximum Tracked Connections (LRU Hash Map capacity)
 * ---------------------------------------------------------------------------
 * The LRU hash map automatically evicts the oldest entry when full.
 * 8192 concurrent connections is suitable for OT/SCADA networks which
 * typically have far fewer active flows than enterprise IT networks.
 * --------------------------------------------------------------------------- */
#define SYNZ_MAX_CONNECTIONS 8192

/* ---------------------------------------------------------------------------
 * Number of network flow features extracted per packet
 * ---------------------------------------------------------------------------
 * These are normalized floating-point values (0.0 - 1.0) representing:
 *   [0..7]   = packet length stats (min, max, mean, stddev, etc.)
 *   [8..15]  = inter-arrival time features
 *   [16..19] = TCP flag distributions (SYN/ACK/FIN/RST ratios)
 *   [20..23] = protocol metadata (IP TTL, TOS, fragment offset)
 * The remaining slots are reserved for future feature expansion.
 * --------------------------------------------------------------------------- */
#define SYNZ_NET_FEATURES 32

/* ===========================================================================
 * struct synz_flow_key — Connection Tracking Key
 * ===========================================================================
 *
 * Used as the key in the LRU hash map to uniquely identify a network flow.
 * A "flow" is a unique combination of (src_ip, dst_ip, src_port, dst_port, proto).
 *
 * This allows us to:
 *   - Reassemble fragmented packets (track state across multiple XDP calls)
 *   - Count per-flow packet statistics (needed for feature extraction)
 *   - Detect port scans (many dst_ports from same src_ip)
 * =========================================================================== */
struct synz_flow_key {
    __u32 src_ip;       /* Source IPv4 address (network byte order)            */
    __u32 dst_ip;       /* Destination IPv4 address (network byte order)       */
    __u16 src_port;     /* Source port (network byte order)                    */
    __u16 dst_port;     /* Destination port (network byte order)               */
    __u8  protocol;     /* IP protocol number (6=TCP, 17=UDP, 1=ICMP)         */
    __u8  _pad[3];      /* Explicit padding for 4-byte alignment on ARM/x86   */
};

/* ===========================================================================
 * struct synz_flow_state — Connection Tracking Value
 * ===========================================================================
 *
 * Stored as the value in the LRU hash map. Accumulates per-flow statistics
 * that the eBPF program updates on every packet. When the flow is "mature"
 * enough (e.g., packet_count >= threshold), the eBPF program extracts the
 * normalized features and submits them to the ring buffer for user-space.
 *
 * WHY TRACK THIS IN KERNEL?
 *   Because XDP runs per-packet, but our AI model needs per-flow features.
 *   We accumulate packet stats here and only emit to user-space when we
 *   have enough data to compute meaningful features (reduces ring buffer
 *   pressure and CPU wake-ups).
 * =========================================================================== */
struct synz_flow_state {
    __u64 first_seen_ns;    /* Timestamp of the first packet in this flow     */
    __u64 last_seen_ns;     /* Timestamp of the most recent packet            */
    __u32 packet_count;     /* Total packets seen in this flow                */
    __u32 byte_count;       /* Total bytes across all packets in this flow    */
    __u16 min_pkt_len;      /* Smallest packet length observed                */
    __u16 max_pkt_len;      /* Largest packet length observed                 */
    __u8  tcp_syn_count;    /* Number of SYN flags seen (connection attempts) */
    __u8  tcp_ack_count;    /* Number of ACK flags seen                       */
    __u8  tcp_fin_count;    /* Number of FIN flags seen (connection teardowns) */
    __u8  tcp_rst_count;    /* Number of RST flags seen (forced resets)       */
    __u8  emitted;          /* 1 if we already sent this flow to user-space   */
    __u8  _pad[3];          /* Alignment padding                              */
};

/* ===========================================================================
 * struct synz_telemetry_event — Ring Buffer Payload
 * ===========================================================================
 *
 * THIS IS THE CRITICAL STRUCT. It is what travels from the kernel (eBPF)
 * through the BPF ring buffer to user-space (C++ orchestrator).
 *
 * The C++ side reads this struct byte-for-byte, copies the net_features into
 * the first 32 slots of the full 384-float tensor, and passes it to the
 * ONNX inference engine. The remaining 352 slots in the tensor come from:
 *   - Slots [32..255]: Additional network features (computed in user-space
 *     from the raw flow stats, e.g., entropy, n-gram analysis)
 *   - Slots [256..383]: CPU telemetry from the Host Telemetry Agent (PMU
 *     data received via UDP)
 *
 * MEMORY LAYOUT WARNING:
 *   This struct must be identical in kernel and user-space. We use
 *   __attribute__((packed)) to prevent the compiler from inserting padding.
 * =========================================================================== */
struct synz_telemetry_event {
    /* --- Flow identification (who is talking to whom) --- */
    __u32 src_ip;           /* Source IPv4 address                             */
    __u32 dst_ip;           /* Destination IPv4 address                        */
    __u16 src_port;         /* Source port                                      */
    __u16 dst_port;         /* Destination port                                 */
    __u8  protocol;         /* IP protocol (TCP=6, UDP=17)                     */
    __u8  threat_flags;     /* Bitfield for fast pre-screening:
                             *   bit 0: suspected port scan
                             *   bit 1: SYN flood pattern
                             *   bit 2: unusual TTL (possible spoofing)
                             *   bit 3: fragmented payload
                             *   bits 4-7: reserved                            */
    __u16 packet_len;       /* Length of the triggering packet                 */

    /* --- Per-flow accumulated statistics --- */
    __u32 flow_packet_count;   /* How many packets in this flow so far        */
    __u32 flow_byte_count;     /* Total bytes in this flow so far             */
    __u64 flow_duration_ns;    /* Duration of the flow in nanoseconds         */

    /* --- Extracted & normalized network features (computed in eBPF) --- */
    /*
     * These 32 floats are the core feature vector extracted at Ring -1.
     * They are pre-normalized to [0.0, 1.0] inside the eBPF program
     * using integer-only arithmetic (eBPF doesn't support FP natively,
     * so we use fixed-point scaling and convert to float here).
     *
     * Feature layout:
     *   [0..7]   = Packet length statistics
     *   [8..15]  = Inter-arrival time features
     *   [16..19] = TCP flag ratio features
     *   [20..23] = Protocol metadata features
     *   [24..31] = Reserved for future features
     */
    __u32 net_features_fixed[SYNZ_NET_FEATURES]; /* Fixed-point Q16.16 format */

    /* --- Timestamp --- */
    __u64 timestamp_ns;     /* Kernel monotonic timestamp (bpf_ktime_get_ns()) */
} __attribute__((packed));

#endif /* SYNZ_XDP_H */
