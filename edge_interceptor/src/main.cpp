/* ============================================================================
 * main.cpp — Synz Phantom Edge Interceptor Entry Point
 * ============================================================================
 *
 * SYNZ SECURITY — The Orchestrator (Main Loop)
 *
 * WHAT THIS FILE DOES:
 *   This is the entry point for the Synz Phantom / Synz Intercept edge
 *   execution engine. It ties together the three core components:
 *
 *   1. PacketReader   — Captures packets via eBPF XDP (or mock)
 *   2. InferenceEngine — Runs the ONNX AI model on the packet features
 *   3. KillSwitch      — Triggers the physical relay to cut the wire
 *
 * EXECUTION FLOW:
 *   ┌──────────────┐     ┌──────────────┐     ┌──────────────┐
 *   │  PacketReader │────→│  ONNX Brain  │────→│  KillSwitch  │
 *   │  (eBPF XDP)  │     │  (Inference)  │     │  (GPIO Relay)│
 *   └──────────────┘     └──────────────┘     └──────────────┘
 *         │                                          │
 *         │            ┌──────────────┐              │
 *         └───────────→│ Synz Core API │←─────────────┘
 *                      │ (HTTP POST)  │
 *                      └──────────────┘
 *
 * DEPLOYMENT MODES:
 *   - Synz Intercept: Physical hardware with eBPF + GPIO relay
 *     $ sudo ./synz_interceptor eth0 ../synz_phantom.onnx
 *
 *   - Synz Phantom: Pure software on a VM/server (no GPIO, uses iptables)
 *     $ sudo ./synz_interceptor eth0 ../synz_phantom.onnx --software-only
 *
 *   - Mock mode (development on Windows/Mac):
 *     Compiled with -DUSE_MOCKS, no root required
 *     $ .\synz_interceptor.exe ..\synz_phantom.onnx
 *
 * ============================================================================ */

#include "inference_engine.h"
#include "packet_reader.h"
#ifdef _WIN32
#include "windows_packet_reader.h"
#endif
#include "kill_switch.h"
#include "software_kill_switch.h"
#include <iostream>
#include <memory>
#include <thread>
#include <chrono>
#include <csignal>
#include <atomic>
#include <cstring>
#include <cstdlib>
#include <queue>
#include <mutex>
#include <condition_variable>
#include <httplib.h>
#include <nlohmann/json.hpp>

using json = nlohmann::json;

/* ===========================================================================
 * Global State
 * ===========================================================================
 * g_running: Atomic flag for graceful shutdown. When SIGINT or SIGTERM
 * is received, the signal handler sets this to false, and the main loop
 * exits cleanly — releasing the GPIO, detaching XDP, and closing the
 * ONNX session.
 * =========================================================================== */
std::atomic<bool> g_running{true};

/* ---------------------------------------------------------------------------
 * Signal handler for SIGINT (Ctrl+C) and SIGTERM (systemd stop)
 * ---------------------------------------------------------------------------
 * IMPORTANT: Signal handlers must be async-signal-safe. We only set an
 * atomic variable here — no I/O, no memory allocation, no locks.
 * --------------------------------------------------------------------------- */
void handle_signal(int) {
    g_running = false;
}

/* ===========================================================================
 * Anomaly Score Thresholds
 * ===========================================================================
 * These thresholds determine the response action based on the Wasserstein
 * anomaly score returned by the ONNX model.
 *
 * The thresholds are tuned based on the QGAN training distribution:
 *   - Normal traffic: scores cluster around 0.05 - 0.30
 *   - Suspicious activity: scores in the 0.40 - 0.70 range
 *   - Known attacks: scores > 0.85
 *   - Zero-day mutations: scores > 0.95 (outside the training distribution)
 * =========================================================================== */
constexpr float THRESHOLD_WARN     = 0.40f;  /* Log warning, no action        */
constexpr float THRESHOLD_ALERT    = 0.70f;  /* Send alert to Synz Core       */
constexpr float THRESHOLD_CRITICAL = 0.95f;  /* ACTIVATE KILL SWITCH          */

/* ===========================================================================
 * Main Entry Point
 * =========================================================================== */
int main(int argc, char** argv) {
    /* -----------------------------------------------------------------------
     * Step 0: Register signal handlers for graceful shutdown
     * ----------------------------------------------------------------------- */
    std::signal(SIGINT, handle_signal);
    std::signal(SIGTERM, handle_signal);

    /* -----------------------------------------------------------------------
     * Step 1: Print startup banner
     * ----------------------------------------------------------------------- */
    std::cout << "═══════════════════════════════════════════════════════" << std::endl;
    std::cout << "  SYNZ PHANTOM — Edge Interceptor v1.0.0" << std::endl;
    std::cout << "  Cyber-Kinetic Active Defense System" << std::endl;
#ifdef USE_MOCKS
    std::cout << "  Mode: MOCK (Development)" << std::endl;
#else
    std::cout << "  Mode: PRODUCTION (eBPF + GPIO)" << std::endl;
#endif
    std::cout << "═══════════════════════════════════════════════════════" << std::endl;

    /* -----------------------------------------------------------------------
     * Step 2: Parse command-line arguments
     * -----------------------------------------------------------------------
     * Usage:
     *   Mock:       synz_interceptor [onnx_model_path]
     *   Production: synz_interceptor [interface] [onnx_model_path]
     * ----------------------------------------------------------------------- */
#ifdef USE_MOCKS
    std::string model_path = (argc > 1) ? argv[1] : "../synz_phantom.onnx";
#else
    std::string iface_name = (argc > 1) ? argv[1] : "eth0";
    std::string model_path = (argc > 2) ? argv[2] : "../synz_phantom.onnx";
#endif

    /* -----------------------------------------------------------------------
     * Step 3: Initialize the Kill Switch (Relay, iptables, or Mock)
     * -----------------------------------------------------------------------
     * In mock mode: Creates a MockKillSwitch that logs to console.
     * In production: Checks SYNZ_KILL_MODE env var.
     *   - "software": Uses SoftwareKillSwitch (iptables)
     *   - "hardware": Uses KillSwitch (GPIO relay)
     *   - "monitor": Uses MockKillSwitch (logs only)
     * ----------------------------------------------------------------------- */
#ifdef USE_MOCKS
    const char* env_kill_mode = std::getenv("SYNZ_KILL_MODE");
    std::string kill_mode = env_kill_mode ? env_kill_mode : "mock";

    std::unique_ptr<IKillSwitch> kill_switch;
    if (kill_mode == "software") {
        kill_switch = std::make_unique<SoftwareKillSwitch>();
    } else {
        kill_switch = std::make_unique<MockKillSwitch>();
    }
#else
    const char* env_kill_mode = std::getenv("SYNZ_KILL_MODE");
    std::string kill_mode = env_kill_mode ? env_kill_mode : "hardware";

    std::unique_ptr<IKillSwitch> kill_switch;
    if (kill_mode == "software") {
        kill_switch = std::make_unique<SoftwareKillSwitch>();
    } else if (kill_mode == "monitor") {
        kill_switch = std::make_unique<MockKillSwitch>(); // Passive mode
    } else {
        kill_switch = std::make_unique<KillSwitch>(); // Default to GPIO
    }
#endif
    std::cout << "  Kill Switch Mode: " << kill_mode << std::endl;

    /* -----------------------------------------------------------------------
     * Step 3.5: Initialize the API Telemetry Reporter
     * ----------------------------------------------------------------------- */
    const char* env_core_url = std::getenv("SYNZ_CORE_URL");
    const char* env_sensor_id = std::getenv("SYNZ_SENSOR_ID");
    const char* env_api_key = std::getenv("SYNZ_API_KEY");

    std::string core_url = env_core_url ? env_core_url : "";
    std::string sensor_id = env_sensor_id ? env_sensor_id : "00000000-0000-0000-0000-000000000000";
    std::string api_key = env_api_key ? env_api_key : "";

    std::queue<json> telemetry_queue;
    std::mutex telemetry_mutex;
    std::condition_variable telemetry_cv;

    std::thread telemetry_worker;
    if (!core_url.empty()) {
        std::cout << "  Synz Core API: " << core_url << std::endl;
        telemetry_worker = std::thread([&]() {
            httplib::Client cli(core_url.c_str());
            cli.set_connection_timeout(2);
            cli.set_read_timeout(5);
            cli.set_write_timeout(5);
            
            while (g_running) {
                json payload;
                {
                    std::unique_lock<std::mutex> lock(telemetry_mutex);
                    telemetry_cv.wait(lock, [&]{ return !telemetry_queue.empty() || !g_running; });
                    if (!g_running && telemetry_queue.empty()) break;
                    payload = telemetry_queue.front();
                    telemetry_queue.pop();
                }

                httplib::Headers headers = {
                    {"Content-Type", "application/json"},
                    {"X-API-Key", api_key}
                };

                auto res = cli.Post("/api/v1/telemetry", headers, payload.dump(), "application/json");
                if (!res) {
                    std::cerr << "⚠️ Failed to POST telemetry: Connection error" << std::endl;
                } else if (res->status != 201) {
                    std::cerr << "⚠️ Failed to POST telemetry: HTTP " << res->status << " " << res->body << std::endl;
                }
            }
        });
    }

    /* -----------------------------------------------------------------------
     * Step 4: Initialize the ONNX Inference Engine
     * -----------------------------------------------------------------------
     * Loads the compressed Synz Phantom model into memory. If the model
     * file is missing, we exit immediately — running without AI inference
     * defeats the entire purpose of the appliance.
     * ----------------------------------------------------------------------- */
    /* Check if the external data file exists when referencing the standard model names */
    if (model_path.find("synz_phantom") != std::string::npos) {
        std::ifstream data_file("synz_phantom.onnx.data");
        if (!data_file.good()) {
            std::cerr << "═══════════════════════════════════════════════════" << std::endl;
            std::cerr << "  FATAL ERROR: Missing external weights data file: synz_phantom.onnx.data" << std::endl;
            std::cerr << "  This file contains the decomposed weights and MUST reside in the" << std::endl;
            std::cerr << "  current working directory of the process for ONNX Runtime to load it." << std::endl;
            std::cerr << "  " << std::endl;
            std::cerr << "  RESOLUTION: Please run the interceptor from the repository root folder:" << std::endl;
            std::cerr << "  .\\edge_interceptor\\build\\Release\\synz_interceptor.exe " << model_path << std::endl;
            std::cerr << "═══════════════════════════════════════════════════" << std::endl;
            return 1;
        }
    }

    InferenceEngine inference;
    try {
        inference.Initialize(model_path);
    } catch (const std::exception& e) {
        std::cerr << "═══════════════════════════════════════════════════" << std::endl;
        std::cerr << "  FATAL: Cannot start without ONNX model." << std::endl;
        std::cerr << "  Path: " << model_path << std::endl;
        std::cerr << "  Error: " << e.what() << std::endl;
        std::cerr << "═══════════════════════════════════════════════════" << std::endl;
        return 1;
    }

    /* -----------------------------------------------------------------------
     * Step 5: Initialize the Packet Reader
     * -----------------------------------------------------------------------
     * In mock mode: Creates a MockPacketReader that generates fake events.
     * In production: Creates a PacketReader that loads the eBPF XDP program
     *                and attaches it to the specified network interface.
     * ----------------------------------------------------------------------- */
#ifdef USE_MOCKS
#ifdef _WIN32
    std::unique_ptr<IPacketReader> reader = std::make_unique<WindowsPacketReader>();
#else
    std::unique_ptr<IPacketReader> reader = std::make_unique<MockPacketReader>();
#endif
#else
    std::unique_ptr<IPacketReader> reader =
        std::make_unique<PacketReader>("../ebpf/synz_xdp.o", iface_name);
#endif

    /* -----------------------------------------------------------------------
     * Step 6: Define the telemetry callback
     * -----------------------------------------------------------------------
     * This callback is invoked by the PacketReader every time a new
     * TelemetryEvent arrives from the eBPF ring buffer (or mock generator).
     *
     * THE CRITICAL PATH:
     *   1. Run ONNX inference → get anomaly score
     *   2. Evaluate score against thresholds
     *   3. If CRITICAL: activate kill switch (cut the wire)
     *   4. Log the result
     *
     * This entire callback must complete as fast as possible because
     * it's called from the ring buffer polling thread. If it takes too
     * long, the ring buffer will fill up and events will be dropped.
     * ----------------------------------------------------------------------- */
    uint64_t event_counter = 0;

    auto on_telemetry = [&](const TelemetryEvent& event) {
        event_counter++;

        /* Measure inference latency for performance monitoring */
        auto t_start = std::chrono::high_resolution_clock::now();

        /* Run the ONNX model on the 384-dim feature vector */
        float anomaly_score = inference.PredictAnomalyScore(event);

        auto t_end = std::chrono::high_resolution_clock::now();
        auto latency_us = std::chrono::duration_cast<std::chrono::microseconds>(
            t_end - t_start).count();

        /* ---------------------------------------------------------------
         * Evaluate the anomaly score and take action
         * --------------------------------------------------------------- */
        if (anomaly_score >= THRESHOLD_CRITICAL) {
            /* ═══════════════════════════════════════════════════════════
             * CRITICAL THREAT — ACTIVATE KILL SWITCH
             * ═══════════════════════════════════════════════════════════ */
            
            // For SoftwareKillSwitch, we need to pass the attacker's IP.
            // Convert network byte order IP back to string format
            char ip_str[INET_ADDRSTRLEN];
            uint32_t ip_host = ntohl(event.src_ip);
            snprintf(ip_str, sizeof(ip_str), "%d.%d.%d.%d",
                     (ip_host >> 24) & 0xFF, (ip_host >> 16) & 0xFF,
                     (ip_host >> 8) & 0xFF, ip_host & 0xFF);

            if (kill_mode == "software") {
                // Call the extended interface method for per-IP blocking
                dynamic_cast<SoftwareKillSwitch*>(kill_switch.get())->BlockIP(ip_str);
            } else {
                // Trigger the physical GPIO relay
                kill_switch->Activate();
            }

            std::cout << "🔴 CRITICAL [" << event_counter << "] "
                      << "Score: " << anomaly_score
                      << " | Latency: " << latency_us << "μs"
                      << " | ACTION: BLOCKED " << ip_str << std::endl;

        } else if (anomaly_score >= THRESHOLD_ALERT) {
            /* HIGH — Alert to Synz Core but don't cut the wire yet */
            std::cout << "🟠 ALERT    [" << event_counter << "] "
                      << "Score: " << anomaly_score
                      << " | Latency: " << latency_us << "μs"
                      << " | ACTION: ALERT SENT" << std::endl;

        } else if (anomaly_score >= THRESHOLD_WARN) {
            /* MEDIUM — Logged for investigation, no immediate action */
            std::cout << "🟡 WARNING  [" << event_counter << "] "
                      << "Score: " << anomaly_score
                      << " | Latency: " << latency_us << "μs" << std::endl;

        } else {
            /* NORMAL — Traffic matches the learned distribution */
            /* Only log every 10th normal event to avoid console spam */
            if (event_counter % 10 == 0) {
                std::cout << "🟢 NORMAL   [" << event_counter << "] "
                          << "Score: " << anomaly_score
                          << " | Latency: " << latency_us << "μs" << std::endl;
            }
        }

        /* ---------------------------------------------------------------
         * Report to Synz Core (if configured and score is high enough)
         * --------------------------------------------------------------- */
        if (!core_url.empty() && anomaly_score >= THRESHOLD_WARN) {
            char ip_str[INET_ADDRSTRLEN];
            uint32_t ip_host = ntohl(event.src_ip);
            snprintf(ip_str, sizeof(ip_str), "%d.%d.%d.%d",
                     (ip_host >> 24) & 0xFF, (ip_host >> 16) & 0xFF,
                     (ip_host >> 8) & 0xFF, ip_host & 0xFF);

            json payload = {
                {"sensorId", sensor_id},
                {"anomalyScore", anomaly_score},
                {"sourceIp", ip_str},
                {"destPort", ntohs(event.dst_port)},
                {"isBlocked", anomaly_score >= THRESHOLD_CRITICAL},
                {"inferenceLatencyUs", latency_us}
            };

            {
                std::lock_guard<std::mutex> lock(telemetry_mutex);
                telemetry_queue.push(payload);
            }
            telemetry_cv.notify_one();
        }
    };

    /* -----------------------------------------------------------------------
     * Step 7: Start the packet reader (begins capturing packets)
     * ----------------------------------------------------------------------- */
    std::cout << std::endl;
    if (!reader->Start(on_telemetry)) {
#if defined(USE_MOCKS) && defined(_WIN32)
        std::cout << "⚠️ Windows Promiscuous packet capture failed (requires Administrator elevation)." << std::endl;
        std::cout << "[WinDivert/Raw] Dynamically falling back to synthetic MockPacketReader (simulation)..." << std::endl;
        reader = std::make_unique<MockPacketReader>();
        reader->Start(on_telemetry);
#else
        std::cerr << "❌ Failed to start packet reader. Exiting." << std::endl;
        return 1;
#endif
    }

    /* -----------------------------------------------------------------------
     * Step 8: Main loop — keep running until SIGINT/SIGTERM
     * -----------------------------------------------------------------------
     * The actual work happens in the PacketReader's background thread
     * and the telemetry callback above. The main thread just sleeps
     * and waits for a shutdown signal.
     * ----------------------------------------------------------------------- */
    std::cout << "Interceptor is LIVE. Press Ctrl+C to shut down." << std::endl;
    std::cout << std::endl;

    while (g_running) {
        std::this_thread::sleep_for(std::chrono::milliseconds(100));
    }

    /* -----------------------------------------------------------------------
     * Step 9: Graceful shutdown
     * -----------------------------------------------------------------------
     * Order matters:
     * 1. Stop the packet reader first (detaches XDP, joins polling thread)
     * 2. The kill switch destructor releases GPIO (relay returns to NC)
     * 3. The inference engine destructor frees ONNX session memory
     * ----------------------------------------------------------------------- */
    std::cout << std::endl;
    std::cout << "═══════════════════════════════════════════════════════" << std::endl;
    std::cout << "  Shutting down Synz Phantom Edge Interceptor" << std::endl;
    std::cout << "  Total events processed: " << event_counter << std::endl;
    std::cout << "  Kill switch activations: "
              << kill_switch->GetActivationCount() << std::endl;
    std::cout << "═══════════════════════════════════════════════════════" << std::endl;

    reader->Stop();

    /* kill_switch and inference are destroyed automatically by unique_ptr */
    return 0;
}
