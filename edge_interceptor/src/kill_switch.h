#pragma once
#include <cstdint>

class IKillSwitch {
public:
    virtual ~IKillSwitch() = default;
    virtual void Activate() = 0;
};

#ifdef USE_MOCKS
class MockKillSwitch : public IKillSwitch {
public:
    void Activate() override;
};
#else
class KillSwitch : public IKillSwitch {
public:
    KillSwitch(int pin_number = 17);
    void Activate() override;
private:
    int pin;
};
#endif
