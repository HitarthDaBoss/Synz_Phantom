#pragma once

#ifdef _WIN32
#include "packet_reader.h"
#include <winsock2.h>
#include <ws2tcpip.h>
#include <atomic>
#include <thread>
#include <string>

#pragma comment(lib, "ws2_32.lib")

class WindowsPacketReader : public IPacketReader {
public:
    WindowsPacketReader();
    ~WindowsPacketReader() override;

    void Start(TelemetryCallback callback) override;
    void Stop() override;

private:
    void CaptureLoop(TelemetryCallback callback);

    std::atomic<bool> running_{false};
    std::thread worker_;
    SOCKET raw_socket_{INVALID_SOCKET};
};
#endif
