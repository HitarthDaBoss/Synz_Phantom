/* ============================================================================
 * kill_switch.cpp — Cyber-Kinetic Trigger Implementation
 * ============================================================================
 *
 * SYNZ SECURITY — The Trigger (Implementation)
 *
 * This file contains two implementations of the IKillSwitch interface:
 *
 * 1. MockKillSwitch (USE_MOCKS) — For development on Windows/Mac.
 *    Just logs to console, no hardware interaction.
 *
 * 2. KillSwitch (production) — Uses libgpiod to control the physical
 *    GPIO pin connected to the Solid-State Relay on the Synz Intercept
 *    carrier board. This is the code that PHYSICALLY CUTS THE WIRE.
 *
 * FAIL-SAFE DESIGN:
 *   The relay is Normally Closed (NC). If this process crashes:
 *   - The kernel releases the GPIO line
 *   - The GPIO returns to its default state (LOW)
 *   - LOW = relay CLOSED = network keeps flowing
 *   - Zero network downtime from software failures
 *
 * ============================================================================ */

#include "kill_switch.h"
#include <iostream>
#include <cstdlib>  /* getenv() */

/* ===========================================================================
 * MOCK IMPLEMENTATION
 * ===========================================================================
 * Used during development and testing on non-Linux platforms.
 * Simulates the relay behavior by tracking state in atomic variables.
 * =========================================================================== */
#ifdef USE_MOCKS

void MockKillSwitch::Activate() {
    /* In production, this would pull the GPIO pin HIGH in < 1 microsecond.
     * Here, we just log and update state. */
    bool was_active = active_.exchange(true);
    if (!was_active) {
        activation_count_.fetch_add(1);
        std::cout << "╔══════════════════════════════════════════════════╗" << std::endl;
        std::cout << "║  [MOCK] ⚡ KILL SWITCH ACTIVATED — WIRE CUT!   ║" << std::endl;
        std::cout << "║  GPIO pin pulled HIGH → Relay OPEN             ║" << std::endl;
        std::cout << "║  Total activations: " << activation_count_.load()
                  << "                           ║" << std::endl;
        std::cout << "╚══════════════════════════════════════════════════╝" << std::endl;
    }
}

void MockKillSwitch::Deactivate() {
    /* In production, this would pull the GPIO pin LOW.
     * The relay closes, restoring the network connection. */
    active_.store(false);
    std::cout << "[MOCK] Kill switch deactivated — wire restored." << std::endl;
}

bool MockKillSwitch::IsActive() const {
    return active_.load();
}

uint64_t MockKillSwitch::GetActivationCount() const {
    return activation_count_.load();
}

/* ===========================================================================
 * PRODUCTION IMPLEMENTATION (libgpiod v2)
 * ===========================================================================
 *
 * libgpiod is the modern Linux API for controlling GPIO pins. It replaced
 * the deprecated /sys/class/gpio sysfs interface. Key advantages:
 *   - Character device based (/dev/gpiochip0) — faster than sysfs
 *   - Proper ownership semantics — kernel auto-releases on process death
 *   - Thread-safe line request API
 *
 * COMPILE REQUIREMENT:
 *   sudo apt install libgpiod-dev
 *   Link with: -lgpiod
 *
 * =========================================================================== */
#else

/* ---------------------------------------------------------------------------
 * We conditionally include libgpiod only on Linux.
 * On Windows (for cross-compilation checking), we provide stubs.
 * --------------------------------------------------------------------------- */
#ifdef __linux__
#include <gpiod.h>
#endif

/* ---------------------------------------------------------------------------
 * GpioImpl — PIMPL (Pointer to Implementation) for libgpiod resources
 * ---------------------------------------------------------------------------
 * We hide the libgpiod types behind this inner class so that:
 *   1. kill_switch.h doesn't need to #include <gpiod.h>
 *   2. Translation units that include kill_switch.h don't pull in
 *      Linux-specific headers (important for cross-platform builds)
 * --------------------------------------------------------------------------- */
class KillSwitch::GpioImpl {
public:
#ifdef __linux__
    struct gpiod_chip *chip = nullptr;      /* Handle to /dev/gpiochipN       */
    struct gpiod_line *line = nullptr;      /* Handle to the specific GPIO pin */
#endif
};

/* ---------------------------------------------------------------------------
 * Constructor — Initialize GPIO
 * ---------------------------------------------------------------------------
 * Opens the GPIO chip, requests the line as an output, and sets the
 * initial value to LOW (relay closed, network flowing).
 *
 * If the environment variables SYNZ_GPIO_CHIP or SYNZ_GPIO_LINE are set,
 * those override the defaults. This allows the DevOps team to configure
 * the hardware mapping without recompiling.
 * --------------------------------------------------------------------------- */
KillSwitch::KillSwitch(const char* chip_name, int line_number)
    : gpio_line_(line_number), gpio_impl_(new GpioImpl())
{
    /* Check for environment variable overrides */
    const char* env_chip = std::getenv("SYNZ_GPIO_CHIP");
    const char* env_line = std::getenv("SYNZ_GPIO_LINE");

    if (env_chip) chip_name = env_chip;
    if (env_line) gpio_line_ = std::atoi(env_line);

    std::cout << "[GPIO] Initializing KillSwitch:" << std::endl;
    std::cout << "       Chip: " << chip_name << std::endl;
    std::cout << "       Line: " << gpio_line_ << std::endl;
    std::cout << "       Mode: Normally Closed (NC) — LOW=flow, HIGH=cut" << std::endl;

#ifdef __linux__
    /* Open the GPIO chip device (/dev/gpiochipN) */
    gpio_impl_->chip = gpiod_chip_open_by_name(chip_name);
    if (!gpio_impl_->chip) {
        std::cerr << "[GPIO] ERROR: Failed to open chip '" << chip_name
                  << "'. Running without hardware relay." << std::endl;
        return;
    }

    /* Request the specific GPIO line as an output */
    gpio_impl_->line = gpiod_chip_get_line(gpio_impl_->chip, gpio_line_);
    if (!gpio_impl_->line) {
        std::cerr << "[GPIO] ERROR: Failed to get line " << gpio_line_
                  << ". Running without hardware relay." << std::endl;
        return;
    }

    /* Request the line as output with initial value 0 (LOW = relay closed).
     * "synz_phantom" is the consumer label — visible in `gpioinfo` output
     * so sysadmins can see which process owns this GPIO line. */
    int ret = gpiod_line_request_output(gpio_impl_->line, "synz_phantom", 0);
    if (ret < 0) {
        std::cerr << "[GPIO] ERROR: Failed to request line as output. "
                  << "Check permissions (needs root or gpio group)." << std::endl;
        return;
    }

    std::cout << "[GPIO] ✅ KillSwitch ready. Relay is CLOSED (network flowing)."
              << std::endl;
#else
    std::cout << "[GPIO] WARNING: Not on Linux — GPIO operations will be no-ops."
              << std::endl;
#endif
}

/* ---------------------------------------------------------------------------
 * Destructor — Release GPIO (FAIL-SAFE)
 * ---------------------------------------------------------------------------
 * When the process exits (normally or via crash), the destructor releases
 * the GPIO line. The kernel then returns the pin to its default state,
 * which for our NC relay means the relay CLOSES and the network flows.
 *
 * This is the critical fail-safe: software crash → network stays up.
 * --------------------------------------------------------------------------- */
KillSwitch::~KillSwitch() {
    /* Ensure relay is closed before releasing */
    if (active_.load()) {
        std::cout << "[GPIO] Deactivating relay before shutdown..." << std::endl;
        Deactivate();
    }

#ifdef __linux__
    if (gpio_impl_->line)
        gpiod_line_release(gpio_impl_->line);
    if (gpio_impl_->chip)
        gpiod_chip_close(gpio_impl_->chip);
#endif

    delete gpio_impl_;
    std::cout << "[GPIO] KillSwitch released. Relay returned to NC state." << std::endl;
}

/* ---------------------------------------------------------------------------
 * Activate() — CUT THE WIRE
 * ---------------------------------------------------------------------------
 * Sets GPIO HIGH → Relay OPENS → Ethernet connection is physically severed.
 *
 * LATENCY: This function must complete in < 1 microsecond.
 * The gpiod_line_set_value() call is a single ioctl() to the kernel,
 * which translates to a single register write on the SoC's GPIO controller.
 *
 * IDEMPOTENT: Calling Activate() when already active is a no-op (we don't
 * re-increment the counter or re-set the GPIO — it's already HIGH).
 * --------------------------------------------------------------------------- */
void KillSwitch::Activate() {
    bool was_active = active_.exchange(true);
    if (!was_active) {
        activation_count_.fetch_add(1);

#ifdef __linux__
        if (gpio_impl_->line) {
            /* THE CRITICAL MOMENT: This single line of code physically
             * severs the Ethernet connection on the carrier board. */
            gpiod_line_set_value(gpio_impl_->line, 1);
        }
#endif

        std::cout << "╔══════════════════════════════════════════════════╗" << std::endl;
        std::cout << "║  ⚡ KILL SWITCH ACTIVATED — WIRE CUT!           ║" << std::endl;
        std::cout << "║  GPIO " << gpio_line_ << " → HIGH → Relay OPEN"
                  << "               ║" << std::endl;
        std::cout << "║  Total activations: " << activation_count_.load()
                  << "                           ║" << std::endl;
        std::cout << "╚══════════════════════════════════════════════════╝" << std::endl;
    }
}

/* ---------------------------------------------------------------------------
 * Deactivate() — RESTORE THE WIRE
 * ---------------------------------------------------------------------------
 * Sets GPIO LOW → Relay CLOSES → Ethernet connection is restored.
 *
 * This is triggered either:
 *   1. By the auto-restore timer (DEFAULT_RESTORE_TIMEOUT_SEC)
 *   2. By a manual command from the Synz Core web dashboard
 *   3. By the destructor during graceful shutdown
 * --------------------------------------------------------------------------- */
void KillSwitch::Deactivate() {
    active_.store(false);

#ifdef __linux__
    if (gpio_impl_->line) {
        gpiod_line_set_value(gpio_impl_->line, 0);
    }
#endif

    std::cout << "[GPIO] Kill switch deactivated — wire restored." << std::endl;
}

bool KillSwitch::IsActive() const {
    return active_.load();
}

uint64_t KillSwitch::GetActivationCount() const {
    return activation_count_.load();
}

#endif /* USE_MOCKS */
