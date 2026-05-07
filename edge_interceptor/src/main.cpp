#include "inference_engine.h"
#include "packet_reader.h"
#include "kill_switch.h"
#include <iostream>
#include <memory>
#include <thread>
#include <chrono>
#include <csignal>
#include <atomic>

std::atomic<bool> g_running{true};

void handle_signal(int) {
    g_running = false;
}

int main(int argc, char** argv) {
    std::signal(SIGINT, handle_signal);
    std::signal(SIGTERM, handle_signal);

    std::cout << "Starting Synz Phantom Edge Interceptor..." << std::endl;

#ifdef USE_MOCKS
    std::unique_ptr<IPacketReader> reader = std::make_unique<MockPacketReader>();
    std::unique_ptr<IKillSwitch> kill_switch = std::make_unique<MockKillSwitch>();
#else
    std::unique_ptr<IPacketReader> reader = std::make_unique<PacketReader>();
    std::unique_ptr<IKillSwitch> kill_switch = std::make_unique<KillSwitch>(17);
#endif

    InferenceEngine inference;
    std::string model_path = (argc > 1) ? argv[1] : "../synz_phantom.onnx";
    try {
        inference.Initialize(model_path);
    } catch (const std::exception& e) {
        std::cerr << "Failed to initialize inference engine. Exiting." << std::endl;
        return 1;
    }

    auto on_telemetry = [&](const TelemetryEvent& event) {
        float anomaly_score = inference.PredictAnomalyScore(event);
        std::cout << "Telemetry parsed. Anomaly Score: " << anomaly_score << std::endl;
        
        if (anomaly_score > 0.95f) {
            kill_switch->Activate();
        }
    };

    reader->Start(on_telemetry);

    while (g_running) {
        std::this_thread::sleep_for(std::chrono::milliseconds(100));
    }

    reader->Stop();
    std::cout << "Shutting down Edge Interceptor." << std::endl;
    return 0;
}
