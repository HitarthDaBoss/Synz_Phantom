#include "kill_switch.h"
#include <iostream>

#ifdef USE_MOCKS

void MockKillSwitch::Activate() {
    std::cout << "[MOCK] THREAT DETECTED! KillSwitch Activated! (GPIO HIGH)" << std::endl;
}

#else
// Real implementation using libgpiod
// NOTE: This is stubbed out for the plan, but would use gpiod_line_request_output

KillSwitch::KillSwitch(int pin_number) : pin(pin_number) {
    std::cout << "[REAL] KillSwitch initialized on GPIO pin " << pin << std::endl;
}

void KillSwitch::Activate() {
    std::cout << "[REAL] THREAT DETECTED! Activating hardware KillSwitch on pin " << pin << "!" << std::endl;
    // gpiod logic here
}

#endif
