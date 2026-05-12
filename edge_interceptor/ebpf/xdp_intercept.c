/* ============================================================================
 * synz_xdp.c — Ring -1 eBPF XDP Packet Interceptor
 * ============================================================================
 *
 * SYNZ SECURITY — The Packet Parser
 *
 * WHAT THIS FILE DOES:
 *   This is the most critical piece of code in the entire Synz ecosystem.
 *   It runs INSIDE the Linux kernel's NIC driver, at "Ring -1" — before
 *   the Linux networking stack (iptables, nftables, socket buffers) ever
 *   sees the packet. This gives us the absolute lowest possible latency.
 *
 * HOW XDP WORKS:
 *   XDP (eXpress Data Path) is a Linux kernel technology that lets us
 *   attach a small eBPF program directly to the network interface card.
 *   Every single packet that arrives on the wire hits THIS code first.
 *   We can inspect it, extract features, and decide what to do with it.
 *
 * CONSTRAINTS (eBPF Kernel Verifier):
 *   - NO unbounded loops (every loop must have a known max iteration count)
 *   - NO function pointers or indirect calls
 *   - NO dynamic memory allocation (malloc/free)
 *   - NO floating-point arithmetic (we use fixed-point Q16.16 instead)
 *   - Stack size limited to 512 bytes
 *   - Must pass the kernel verifier's static analysis or it won't load
 *
 * COMPILATION:
 *   clang -target bpf -O2 -g -c synz_xdp.c -o synz_xdp.o
 *
 * ATTACHMENT:
 *   The compiled .o file is loaded into the kernel by the C++ orchestrator
 *   (packet_reader.cpp) using libbpf, and attached to the specified
 *   network interface (e.g., eth0).
 *
 * ============================================================================ */

#include <linux/bpf.h>
#include <linux/if_ether.h>   /* struct ethhdr — Ethernet frame header        */
#include <linux/ip.h>         /* struct iphdr — IPv4 header                    */
#include <linux/tcp.h>        /* struct tcphdr — TCP header                    */
#include <linux/udp.h>        /* struct udphdr — UDP header                    */
#include <linux/in.h>         /* IPPROTO_TCP, IPPROTO_UDP constants           */
#include <bpf/bpf_helpers.h>  /* BPF helper functions (bpf_ringbuf_reserve)   */
#include <bpf/bpf_endian.h>   /* bpf_ntohs, bpf_ntohl — byte order conversion */

#include "synz_xdp.h"         /* Shared structs with user-space               */

/* ===========================================================================
 * BPF MAP DEFINITIONS
 * ===========================================================================
 *
 * Maps are the primary communication mechanism in eBPF. They are kernel
 * data structures that persist across XDP invocations and can be read
 * from both kernel-space (this code) and user-space (our C++ orchestrator).
 * =========================================================================== */

/* ---------------------------------------------------------------------------
 * Connection Tracking Map (LRU Hash)
 * ---------------------------------------------------------------------------
 * TYPE: BPF_MAP_TYPE_LRU_HASH
 *   - LRU = Least Recently Used. When the map is full, the oldest entry
 *     is automatically evicted. This is critical because we can't do
 *     garbage collection in eBPF — the kernel handles eviction for us.
 *
 * PURPOSE:
 *   Track per-flow state (packet counts, byte counts, timing) across
 *   multiple XDP invocations. Each time a packet arrives for an existing
 *   flow, we UPDATE the existing entry. When the flow accumulates enough
 *   packets (MIN_PACKETS_BEFORE_EMIT), we extract features and send
 *   the telemetry event to user-space via the ring buffer.
 *
 * WHY NOT HASH MAP?
 *   A regular BPF_MAP_TYPE_HASH would fill up and start rejecting inserts,
 *   which would cause us to miss new connections. LRU guarantees we always
 *   have room — at the cost of forgetting old flows (which is fine, because
 *   old flows are no longer relevant for real-time threat detection).
 * --------------------------------------------------------------------------- */
struct {
    __uint(type, BPF_MAP_TYPE_LRU_HASH);
    __uint(max_entries, SYNZ_MAX_CONNECTIONS);
    __type(key, struct synz_flow_key);
    __type(value, struct synz_flow_state);
} conntrack_map SEC(".maps");

/* ---------------------------------------------------------------------------
 * Telemetry Ring Buffer
 * ---------------------------------------------------------------------------
 * TYPE: BPF_MAP_TYPE_RINGBUF
 *   - A lock-free, multi-producer, single-consumer circular buffer.
 *   - The eBPF program (kernel) writes events into it.
 *   - The C++ orchestrator (user-space) polls it using ring_buffer__poll().
 *
 * WHY RING BUFFER (not PERF_EVENT_ARRAY)?
 *   Ring buffers are the modern replacement for perf event arrays in eBPF.
 *   They are more efficient: zero-copy reads, no per-CPU allocation needed,
 *   and they support variable-length records. Most importantly, they don't
 *   require the user-space side to call read() per-CPU — a single poll()
 *   drains all events, which is critical for our latency budget.
 * --------------------------------------------------------------------------- */
struct {
    __uint(type, BPF_MAP_TYPE_RINGBUF);
    __uint(max_entries, SYNZ_RINGBUF_SIZE);
} telemetry_ringbuf SEC(".maps");

/* ---------------------------------------------------------------------------
 * Configuration: Minimum packets before we emit a telemetry event
 * ---------------------------------------------------------------------------
 * We don't want to send a ring buffer event for every single packet —
 * that would flood user-space and waste CPU cycles waking up the
 * orchestrator. Instead, we accumulate per-flow stats and only emit
 * when we have enough data to compute meaningful features.
 *
 * For OT/SCADA networks (low traffic, high-value), 4 packets is a good
 * threshold. For high-throughput IT networks, this could be raised.
 * --------------------------------------------------------------------------- */
#define MIN_PACKETS_BEFORE_EMIT 4

/* ===========================================================================
 * HELPER: Safe Pointer Bounds Check
 * ===========================================================================
 *
 * The eBPF verifier REQUIRES that every memory access through a packet
 * pointer is explicitly bounds-checked. If we access `data + offset`
 * without first proving that `data + offset + size <= data_end`, the
 * verifier will reject the program.
 *
 * This macro wraps that pattern so we don't repeat it everywhere.
 * =========================================================================== */
#define BOUNDS_CHECK(ptr, offset, data_end) \
    (((void *)(ptr) + (offset)) > (data_end))

/* ===========================================================================
 * XDP PROGRAM ENTRY POINT
 * ===========================================================================
 *
 * SEC("xdp") tells the kernel this function should be attached to the
 * XDP hook point on a network interface.
 *
 * PARAMETERS:
 *   ctx — The XDP metadata context. Contains pointers to the start and
 *          end of the raw packet data in the NIC's DMA buffer.
 *
 * RETURN VALUES:
 *   XDP_PASS — Let the packet continue through the normal Linux network
 *              stack. This is our DEFAULT action. We are NOT doing packet
 *              filtering here — the physical relay handles blocking.
 *   XDP_DROP — Silently drop the packet (soft-block fallback).
 *   XDP_TX   — Bounce the packet back out the same interface.
 *
 * EXECUTION FLOW:
 *   1. Parse Ethernet header → extract EtherType
 *   2. If IPv4: parse IP header → extract protocol, addresses
 *   3. If TCP/UDP: parse transport header → extract ports, flags
 *   4. Build flow key → look up in connection tracking map
 *   5. Update flow state (packet count, byte count, timing)
 *   6. If flow is "mature" (enough packets): extract features, emit to ringbuf
 *   7. Return XDP_PASS (always — let the relay do the blocking)
 * =========================================================================== */
SEC("xdp")
int synz_xdp_intercept(struct xdp_md *ctx)
{
    /* -----------------------------------------------------------------------
     * Step 1: Get packet boundaries
     * -----------------------------------------------------------------------
     * ctx->data and ctx->data_end are pointers into the NIC's DMA buffer.
     * This is ZERO-COPY — we're reading directly from the NIC's memory
     * without any kernel buffer allocation.
     * ----------------------------------------------------------------------- */
    void *data     = (void *)(long)ctx->data;
    void *data_end = (void *)(long)ctx->data_end;

    /* -----------------------------------------------------------------------
     * Step 2: Parse Ethernet header (14 bytes)
     * -----------------------------------------------------------------------
     * Every packet on an Ethernet network starts with a 14-byte header:
     *   - 6 bytes: destination MAC address
     *   - 6 bytes: source MAC address
     *   - 2 bytes: EtherType (0x0800 = IPv4, 0x86DD = IPv6)
     *
     * We MUST bounds-check before accessing any field — the verifier
     * requires proof that we won't read past data_end.
     * ----------------------------------------------------------------------- */
    struct ethhdr *eth = data;
    if (BOUNDS_CHECK(eth, sizeof(*eth), data_end))
        return XDP_PASS;  /* Packet too short to be valid Ethernet */

    /* We only process IPv4 packets. IPv6 support is a future addition. */
    if (eth->h_proto != bpf_htons(ETH_P_IP))
        return XDP_PASS;

    /* -----------------------------------------------------------------------
     * Step 3: Parse IPv4 header (20+ bytes)
     * -----------------------------------------------------------------------
     * The IP header sits immediately after the Ethernet header.
     * We extract: source IP, destination IP, protocol, total length, TTL.
     * ----------------------------------------------------------------------- */
    struct iphdr *iph = (void *)(eth + 1);
    if (BOUNDS_CHECK(iph, sizeof(*iph), data_end))
        return XDP_PASS;  /* Truncated IP header */

    /* Calculate actual IP header length (IHL field, in 32-bit words) */
    __u32 ip_hdr_len = iph->ihl * 4;
    if (ip_hdr_len < sizeof(struct iphdr))
        return XDP_PASS;  /* Malformed: IHL too small */

    /* We only handle TCP and UDP — the two protocols that carry payloads
     * which could contain ransomware command-and-control traffic. */
    if (iph->protocol != IPPROTO_TCP && iph->protocol != IPPROTO_UDP)
        return XDP_PASS;

    /* -----------------------------------------------------------------------
     * Step 4: Parse Transport header (TCP or UDP)
     * -----------------------------------------------------------------------
     * We need the source port, destination port, and (for TCP) the flags.
     * TCP flags tell us about the connection state:
     *   - SYN: new connection attempt
     *   - ACK: acknowledgment
     *   - FIN: graceful close
     *   - RST: forced reset (often indicates scanning or attack)
     * ----------------------------------------------------------------------- */
    void *transport = (void *)iph + ip_hdr_len;
    __u16 src_port = 0, dst_port = 0;
    __u8 tcp_syn = 0, tcp_ack = 0, tcp_fin = 0, tcp_rst = 0;
    __u16 packet_len = bpf_ntohs(iph->tot_len);

    if (iph->protocol == IPPROTO_TCP) {
        struct tcphdr *tcph = transport;
        if (BOUNDS_CHECK(tcph, sizeof(*tcph), data_end))
            return XDP_PASS;

        src_port = tcph->source;
        dst_port = tcph->dest;
        tcp_syn  = tcph->syn;
        tcp_ack  = tcph->ack;
        tcp_fin  = tcph->fin;
        tcp_rst  = tcph->rst;
    } else {
        /* UDP */
        struct udphdr *udph = transport;
        if (BOUNDS_CHECK(udph, sizeof(*udph), data_end))
            return XDP_PASS;

        src_port = udph->source;
        dst_port = udph->dest;
    }

    /* -----------------------------------------------------------------------
     * Step 5: Build flow key and look up in connection tracking map
     * -----------------------------------------------------------------------
     * The flow key uniquely identifies a network "conversation" between
     * two endpoints. We use it to accumulate per-flow statistics across
     * multiple packets, which is essential for computing meaningful
     * features for the AI model.
     * ----------------------------------------------------------------------- */
    struct synz_flow_key key = {
        .src_ip   = iph->saddr,
        .dst_ip   = iph->daddr,
        .src_port = src_port,
        .dst_port = dst_port,
        .protocol = iph->protocol,
    };

    /* Look up existing flow state */
    struct synz_flow_state *state = bpf_map_lookup_elem(&conntrack_map, &key);

    if (!state) {
        /* ---------------------------------------------------------------
         * New flow: create initial state
         * ---------------------------------------------------------------
         * This is the first packet we've seen for this (src, dst, port, proto)
         * combination. Initialize the tracking state.
         * --------------------------------------------------------------- */
        struct synz_flow_state new_state = {
            .first_seen_ns = bpf_ktime_get_ns(),
            .last_seen_ns  = bpf_ktime_get_ns(),
            .packet_count  = 1,
            .byte_count    = packet_len,
            .min_pkt_len   = packet_len,
            .max_pkt_len   = packet_len,
            .tcp_syn_count = tcp_syn,
            .tcp_ack_count = tcp_ack,
            .tcp_fin_count = tcp_fin,
            .tcp_rst_count = tcp_rst,
            .emitted       = 0,
        };

        bpf_map_update_elem(&conntrack_map, &key, &new_state, BPF_ANY);
        return XDP_PASS;
    }

    /* -----------------------------------------------------------------------
     * Step 6: Update existing flow state
     * ----------------------------------------------------------------------- */
    state->last_seen_ns = bpf_ktime_get_ns();
    state->packet_count += 1;
    state->byte_count   += packet_len;

    /* Track packet size extremes */
    if (packet_len < state->min_pkt_len) state->min_pkt_len = packet_len;
    if (packet_len > state->max_pkt_len) state->max_pkt_len = packet_len;

    /* Accumulate TCP flag counts */
    state->tcp_syn_count += tcp_syn;
    state->tcp_ack_count += tcp_ack;
    state->tcp_fin_count += tcp_fin;
    state->tcp_rst_count += tcp_rst;

    /* -----------------------------------------------------------------------
     * Step 7: Emit telemetry event when flow is mature
     * -----------------------------------------------------------------------
     * We only emit ONCE per flow (state->emitted flag) and only after
     * we've seen enough packets (MIN_PACKETS_BEFORE_EMIT) to compute
     * meaningful statistical features.
     *
     * This dramatically reduces ring buffer pressure compared to emitting
     * on every single packet. On a 1Gbps link, that could be 100K+ pps —
     * but we only emit ~1 event per connection.
     * ----------------------------------------------------------------------- */
    if (state->packet_count >= MIN_PACKETS_BEFORE_EMIT && !state->emitted) {
        /* Reserve space in the ring buffer (zero-copy) */
        struct synz_telemetry_event *event =
            bpf_ringbuf_reserve(&telemetry_ringbuf, sizeof(*event), 0);

        if (!event) {
            /* Ring buffer is full — user-space isn't draining fast enough.
             * This is a performance issue, not a security issue.
             * The packet still passes through; we just lose this telemetry. */
            return XDP_PASS;
        }

        /* Fill in flow identification */
        event->src_ip   = key.src_ip;
        event->dst_ip   = key.dst_ip;
        event->src_port = key.src_port;
        event->dst_port = key.dst_port;
        event->protocol = key.protocol;

        /* Packet metadata */
        event->packet_len        = packet_len;
        event->flow_packet_count = state->packet_count;
        event->flow_byte_count   = state->byte_count;
        event->flow_duration_ns  = state->last_seen_ns - state->first_seen_ns;
        event->timestamp_ns      = bpf_ktime_get_ns();

        /* -------------------------------------------------------------------
         * Build threat_flags bitfield (fast pre-screening)
         * -------------------------------------------------------------------
         * These flags give the user-space orchestrator a quick hint about
         * suspicious patterns, BEFORE the full ONNX inference runs.
         * The orchestrator can use these to prioritize certain events.
         * ------------------------------------------------------------------- */
        event->threat_flags = 0;

        /* Bit 0: Suspected port scan — many SYN without ACK */
        if (state->tcp_syn_count > 3 && state->tcp_ack_count == 0)
            event->threat_flags |= 0x01;

        /* Bit 1: SYN flood pattern — overwhelming SYN count */
        if (state->tcp_syn_count > 20)
            event->threat_flags |= 0x02;

        /* Bit 2: Unusual TTL (possible IP spoofing) */
        if (iph->ttl < 10 || iph->ttl > 200)
            event->threat_flags |= 0x04;

        /* -------------------------------------------------------------------
         * Extract network features (fixed-point Q16.16 format)
         * -------------------------------------------------------------------
         * eBPF does NOT support floating-point arithmetic. We use fixed-point
         * representation where the value is stored as (real_value * 65536).
         * The user-space C++ code converts back: float_val = fixed / 65536.0f
         *
         * Example: A normalized value of 0.75 is stored as:
         *   0.75 * 65536 = 49152 (stored as __u32)
         *
         * We bound-check the array index to make the verifier happy.
         * ------------------------------------------------------------------- */

        /* Feature [0]: Normalized mean packet length (0-1500 → 0.0-1.0) */
        __u32 mean_pkt_len = 0;
        if (state->packet_count > 0)
            mean_pkt_len = state->byte_count / state->packet_count;
        event->net_features_fixed[0] = (mean_pkt_len * 65536) / 1500;

        /* Feature [1]: Min packet length (normalized) */
        event->net_features_fixed[1] = ((__u32)state->min_pkt_len * 65536) / 1500;

        /* Feature [2]: Max packet length (normalized) */
        event->net_features_fixed[2] = ((__u32)state->max_pkt_len * 65536) / 1500;

        /* Feature [3]: Packet length range (max - min, normalized) */
        __u32 pkt_range = state->max_pkt_len - state->min_pkt_len;
        event->net_features_fixed[3] = (pkt_range * 65536) / 1500;

        /* Feature [4]: Flow duration (normalized to 60 seconds max) */
        __u64 duration_ms = state->flow_duration_ns / 1000000;
        if (duration_ms > 60000) duration_ms = 60000;
        event->net_features_fixed[4] = (__u32)((duration_ms * 65536) / 60000);

        /* Feature [5]: Packets per second (normalized to 10000 pps max) */
        __u32 pps = 0;
        if (duration_ms > 0)
            pps = (state->packet_count * 1000) / (__u32)duration_ms;
        if (pps > 10000) pps = 10000;
        event->net_features_fixed[5] = (pps * 65536) / 10000;

        /* Features [16..19]: TCP flag ratios (if TCP) */
        if (state->packet_count > 0 && key.protocol == IPPROTO_TCP) {
            __u32 total = state->packet_count;
            event->net_features_fixed[16] = ((__u32)state->tcp_syn_count * 65536) / total;
            event->net_features_fixed[17] = ((__u32)state->tcp_ack_count * 65536) / total;
            event->net_features_fixed[18] = ((__u32)state->tcp_fin_count * 65536) / total;
            event->net_features_fixed[19] = ((__u32)state->tcp_rst_count * 65536) / total;
        }

        /* Feature [20]: IP TTL (normalized to 255) */
        event->net_features_fixed[20] = ((__u32)iph->ttl * 65536) / 255;

        /* Zero remaining features (reserved for future expansion) */
        #pragma unroll
        for (int i = 6; i < 16; i++)
            event->net_features_fixed[i] = 0;
        #pragma unroll
        for (int i = 21; i < SYNZ_NET_FEATURES; i++)
            event->net_features_fixed[i] = 0;

        /* Submit the event to the ring buffer (wakes up user-space poller) */
        bpf_ringbuf_submit(event, 0);

        /* Mark this flow as emitted so we don't send duplicates */
        state->emitted = 1;
    }

    /* -----------------------------------------------------------------------
     * ALWAYS return XDP_PASS
     * -----------------------------------------------------------------------
     * We NEVER drop packets in XDP. The physical Solid-State Relay is
     * responsible for cutting the wire. XDP's job is only to OBSERVE and
     * EXTRACT features. If we dropped packets here, we'd be implementing
     * a software firewall — that's not what Synz does. We are a
     * cyber-kinetic defense system that physically severs the connection.
     * ----------------------------------------------------------------------- */
    return XDP_PASS;
}

/* ---------------------------------------------------------------------------
 * GPL License Declaration
 * ---------------------------------------------------------------------------
 * The eBPF verifier REQUIRES a GPL-compatible license to use certain
 * BPF helper functions (like bpf_ktime_get_ns and bpf_ringbuf_reserve).
 * This is a kernel requirement, not a choice.
 * --------------------------------------------------------------------------- */
char _license[] SEC("license") = "GPL";
