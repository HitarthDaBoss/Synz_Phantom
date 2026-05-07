#pragma once
#include <vector>
#include <cstdint>

// 384 dimensions: 256 for network flow stats, 128 for CPU telemetry
constexpr size_t TELEMETRY_DIM = 384;

// The struct that gets passed from the ring buffer to user space
struct TelemetryEvent {
    uint32_t src_ip;
    uint32_t dst_ip;
    uint16_t src_port;
    uint16_t dst_port;
    float features[TELEMETRY_DIM]; // Normalised 0.0 - 1.0
};
