#include "packet_reader.h"
#include <iostream>
#include <thread>
#include <chrono>

#ifdef USE_MOCKS

void MockPacketReader::Start(TelemetryCallback callback) {
    std::cout << "[MOCK] Starting PacketReader..." << std::endl;
    running = true;
    
    // Simulate incoming packets
    std::thread([this, callback]() {
        while (running) {
            std::this_thread::sleep_for(std::chrono::seconds(2));
            TelemetryEvent event = {};
            event.src_ip = 123456789;
            // Fill with some dummy data
            for (int i = 0; i < TELEMETRY_DIM; ++i) {
                event.features[i] = 0.5f;
            }
            callback(event);
        }
    }).detach();
}

void MockPacketReader::Stop() {
    std::cout << "[MOCK] Stopping PacketReader..." << std::endl;
    running = false;
}

#else

// Real libbpf implementation would go here
void PacketReader::Start(TelemetryCallback callback) {
    std::cout << "[REAL] Starting PacketReader (libbpf)..." << std::endl;
    // 1. Load BPF object
    // 2. Attach to XDP hook
    // 3. Setup ring buffer polling loop
    // 4. On ring buffer event, parse into TelemetryEvent and call callback
    std::cout << "Warning: Real implementation requires eBPF compilation." << std::endl;
}

void PacketReader::Stop() {
    std::cout << "[REAL] Stopping PacketReader..." << std::endl;
}

#endif
