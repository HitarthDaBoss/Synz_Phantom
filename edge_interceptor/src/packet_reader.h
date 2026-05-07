#pragma once
#include "common.h"
#include <functional>

using TelemetryCallback = std::function<void(const TelemetryEvent&)>;

class IPacketReader {
public:
    virtual ~IPacketReader() = default;
    virtual void Start(TelemetryCallback callback) = 0;
    virtual void Stop() = 0;
};

#ifdef USE_MOCKS
class MockPacketReader : public IPacketReader {
public:
    void Start(TelemetryCallback callback) override;
    void Stop() override;
private:
    bool running = false;
};
#else
class PacketReader : public IPacketReader {
public:
    void Start(TelemetryCallback callback) override;
    void Stop() override;
};
#endif
