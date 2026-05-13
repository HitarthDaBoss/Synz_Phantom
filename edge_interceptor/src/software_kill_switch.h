/* ============================================================================
 * software_kill_switch.h — Software-Only Threat Blocking (iptables/nftables)
 * ============================================================================
 *
 * SYNZ SECURITY — Synz Phantom Software Kill Switch
 *
 * WHAT THIS FILE DOES:
 *   Implements the IKillSwitch interface using Linux iptables/nftables
 *   instead of a physical GPIO relay. This is used for:
 *
 *   1. Synz Phantom trial deployments (pure software, no hardware)
 *   2. Cloud/VM environments where GPIO doesn't exist
 *   3. Proof-of-concept demos before committing to hardware
 *
 * HOW IT WORKS:
 *   When Activate() is called with a source IP, we execute:
 *     iptables -I INPUT -s <attacker_ip> -j DROP
 *     iptables -I FORWARD -s <attacker_ip> -j DROP
 *
 *   This instantly blocks all traffic from the attacker's IP at the
 *   kernel's netfilter layer. It's not as fast as a physical relay
 *   (~1ms vs ~1μs), but it achieves the same goal: isolating the threat.
 *
 * STANDALONE MODE:
 *   This kill switch works completely standalone — no Synz Core API
 *   required. It logs all blocks to syslog and maintains a local
 *   blocklist file for persistence across daemon restarts.
 *
 * ============================================================================ */

#pragma once
#include "kill_switch.h"
#include <string>
#include <vector>
#include <mutex>
#include <fstream>

/* ===========================================================================
 * SoftwareKillSwitch — iptables-based blocking for Synz Phantom
 * =========================================================================== */
class SoftwareKillSwitch : public IKillSwitch {
public:
    /* Construct with path to the persistent blocklist file.
     * Blocked IPs are saved here so they survive daemon restarts. */
#ifdef _WIN32
    SoftwareKillSwitch(const std::string& blocklist_path = "synz_blocklist.txt");
#else
    SoftwareKillSwitch(const std::string& blocklist_path = "/var/lib/synz-phantom/blocklist.txt");
#endif
    ~SoftwareKillSwitch() override;

    /* Activate() — Block all traffic from the most recent attacker IP.
     * Executes: iptables -I INPUT -s <ip> -j DROP
     * Also adds a FORWARD rule for inline deployments. */
    void Activate() override;

    /* Deactivate() — Remove ALL iptables blocks and clear the blocklist.
     * Used for manual unblock from the Synz Core dashboard. */
    void Deactivate() override;

    bool IsActive() const override;
    uint64_t GetActivationCount() const override;

    /* BlockIP() — Block a specific IP address.
     * This is the extended interface used by main.cpp to pass the
     * actual attacker IP from the TelemetryEvent. */
    void BlockIP(const std::string& ip);

    /* UnblockIP() — Remove the block for a specific IP. */
    void UnblockIP(const std::string& ip);

    /* GetBlockedIPs() — Return the current blocklist (for status reporting). */
    std::vector<std::string> GetBlockedIPs() const;

    /* LoadBlocklist() — Restore blocks from the persistent file on startup. */
    void LoadBlocklist();

private:
    std::string blocklist_path_;
    std::vector<std::string> blocked_ips_;
    mutable std::mutex mutex_;
    std::atomic<bool> active_{false};
    std::atomic<uint64_t> activation_count_{0};

    /* Execute an OS-level firewall command. Returns true on success. */
    bool ExecuteSystemCommand(const std::string& cmd);

    /* Save the current blocklist to disk for persistence. */
    void SaveBlocklist();
};
