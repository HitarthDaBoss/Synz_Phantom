/* ============================================================================
 * kill_switch.h — Cyber-Kinetic Trigger Interface (GPIO Relay Control)
 * ============================================================================
 *
 * SYNZ SECURITY — The Trigger
 *
 * WHAT THIS DOES:
 *   Controls the physical Solid-State Relay (SSR) that is hardwired
 *   between the two Ethernet PHYs on the Synz Intercept carrier board.
 *   When Activate() is called, the GPIO pin is pulled HIGH, which opens
 *   the Normally Closed relay, physically severing the Ethernet connection.
 *
 * HARDWARE CONTEXT:
 *   - The relay is a Normally Closed (NC) type. This means:
 *     - GPIO LOW  (default) → relay CLOSED → network flows normally
 *     - GPIO HIGH (threat)  → relay OPEN   → network cable is CUT
 *
 *   - This fail-safe design ensures that if the software crashes, the
 *     relay stays CLOSED and the network keeps flowing. We never cause
 *     a network outage due to a software bug.
 *
 *   - The physical relay switch time is < 1 microsecond (solid-state).
 *     Combined with eBPF extraction (~10us) + ONNX inference (~30us),
 *     total time from packet arrival to wire cut is < 50 microseconds.
 *
 * MOCK MODE:
 *   When compiled with -DUSE_MOCKS (for development on Windows/Mac),
 *   the MockKillSwitch simply logs to console instead of toggling GPIO.
 *
 * REAL MODE:
 *   Uses libgpiod v2 (Linux GPIO character device interface) to control
 *   the hardware pin. libgpiod is the modern replacement for the deprecated
 *   /sys/class/gpio sysfs interface.
 *
 * ============================================================================ */

#pragma once
#include <cstdint>
#include <atomic>
#include <chrono>

/* ===========================================================================
 * Interface: IKillSwitch
 * ===========================================================================
 * Abstract interface so the main loop doesn't need to know whether we're
 * running on real hardware or in mock mode. Dependency injection via
 * compile-time polymorphism (#ifdef USE_MOCKS).
 * =========================================================================== */
class IKillSwitch {
public:
    virtual ~IKillSwitch() = default;

    /* Activate() — Pull GPIO HIGH to open the relay and cut the wire.
     *
     * LATENCY REQUIREMENT: This function must complete in < 1 microsecond.
     * It MUST NOT allocate memory, acquire locks, or perform I/O beyond
     * the single GPIO write. The orchestrator calls this from the
     * inference hot path.
     *
     * THREAD SAFETY: Must be safe to call from any thread (the inference
     * callback may run on a different thread than the main loop). */
    virtual void Activate() = 0;

    /* Deactivate() — Pull GPIO LOW to close the relay and restore the wire.
     *
     * Called when the SOC operator manually restores the connection via
     * the Synz Core web dashboard, or when the auto-restore timer expires. */
    virtual void Deactivate() = 0;

    /* IsActive() — Returns true if the relay is currently OPEN (wire cut). */
    virtual bool IsActive() const = 0;

    /* GetActivationCount() — Total number of times the relay has been triggered.
     * Used by the telemetry reporter to include in the HTTP POST to Synz Core. */
    virtual uint64_t GetActivationCount() const = 0;
};

/* ===========================================================================
 * Configuration Constants
 * =========================================================================== */

/* Default GPIO chip device. On most Linux SBCs (Raspberry Pi, BeagleBone,
 * Jetson), the main GPIO controller is /dev/gpiochip0.
 * On custom carrier boards, this may differ. Configurable at runtime
 * via the SYNZ_GPIO_CHIP environment variable. */
constexpr const char* DEFAULT_GPIO_CHIP = "gpiochip0";

/* Default GPIO line (pin number). GPIO 17 is commonly used for relay
 * control on Raspberry Pi-compatible boards.
 * Configurable at runtime via the SYNZ_GPIO_LINE environment variable. */
constexpr int DEFAULT_GPIO_LINE = 17;

/* Auto-restore timeout in seconds. After the relay fires, it will
 * automatically re-close after this many seconds. Set to 0 to require
 * manual restoration from the Synz Core dashboard.
 * Configurable via SYNZ_RELAY_RESTORE_SECONDS. */
constexpr int DEFAULT_RESTORE_TIMEOUT_SEC = 30;

/* ===========================================================================
 * MockKillSwitch — Development/Testing Implementation
 * ===========================================================================
 * Used when compiling with -DUSE_MOCKS on non-Linux platforms (Windows/Mac).
 * Logs all actions to console and tracks state in memory.
 * =========================================================================== */
#ifdef USE_MOCKS
class MockKillSwitch : public IKillSwitch {
public:
    void Activate() override;
    void Deactivate() override;
    bool IsActive() const override;
    uint64_t GetActivationCount() const override;
private:
    std::atomic<bool> active_{false};
    std::atomic<uint64_t> activation_count_{0};
};

/* ===========================================================================
 * KillSwitch — Production libgpiod Implementation
 * ===========================================================================
 * Uses libgpiod v2 to control the physical GPIO pin connected to the
 * Normally Closed Solid-State Relay on the Synz Intercept carrier board.
 *
 * LIFECYCLE:
 *   1. Constructor: Opens GPIO chip, requests the line as output, sets LOW
 *   2. Activate():  Sets GPIO HIGH → relay opens → wire is cut
 *   3. Deactivate(): Sets GPIO LOW → relay closes → wire restored
 *   4. Destructor: Releases GPIO line → relay returns to NC state (safe)
 *
 * The destructor's release behavior is the fail-safe: if the process
 * crashes or is killed (SIGKILL), the kernel releases the GPIO line,
 * which returns to its default state (LOW = relay closed = network flows).
 * =========================================================================== */
#else
class KillSwitch : public IKillSwitch {
public:
    /* Construct with optional GPIO chip name and line number.
     * Reads from environment variables SYNZ_GPIO_CHIP and SYNZ_GPIO_LINE
     * if available; otherwise uses the defaults. */
    KillSwitch(const char* chip_name = DEFAULT_GPIO_CHIP,
               int line_number = DEFAULT_GPIO_LINE);
    ~KillSwitch() override;

    /* GPIO operations — see IKillSwitch for documentation */
    void Activate() override;
    void Deactivate() override;
    bool IsActive() const override;
    uint64_t GetActivationCount() const override;

private:
    int gpio_line_;                      /* GPIO line number on the chip       */
    std::atomic<bool> active_{false};    /* Current relay state                */
    std::atomic<uint64_t> activation_count_{0};

    /* Opaque pointer to libgpiod resources (PIMPL pattern to avoid
     * pulling libgpiod headers into every translation unit) */
    class GpioImpl;
    GpioImpl* gpio_impl_;
};
#endif
