/* ============================================================================
 * software_kill_switch.cpp — iptables-Based Threat Blocking
 * ============================================================================
 *
 * SYNZ SECURITY — Synz Phantom Software Kill Switch (Implementation)
 *
 * Uses iptables to block attacker IPs at the kernel netfilter layer.
 * Maintains a persistent blocklist file so blocks survive daemon restarts.
 *
 * REQUIRES:
 *   - Root privileges (iptables needs CAP_NET_ADMIN)
 *   - iptables installed (standard on all Linux distributions)
 *   - /var/lib/synz-phantom/ directory (created by install script)
 *
 * ============================================================================ */

#include "software_kill_switch.h"
#include <iostream>
#include <sstream>
#include <algorithm>
#include <cstdlib>  /* system() */
#ifndef _WIN32
#include <syslog.h> /* syslog() for daemon logging */
#else
#include <cstdio>
#define LOG_INFO 6
#define LOG_ERR 3
#define LOG_WARNING 4
#define syslog(level, ...) do { printf(__VA_ARGS__); printf("\n"); } while(0)
#endif

/* ---------------------------------------------------------------------------
 * Constructor — Initialize and restore previous blocks
 * --------------------------------------------------------------------------- */
SoftwareKillSwitch::SoftwareKillSwitch(const std::string& blocklist_path)
    : blocklist_path_(blocklist_path)
{
    syslog(LOG_INFO, "SynzPhantom: Software KillSwitch initialized (iptables mode)");
    syslog(LOG_INFO, "SynzPhantom: Blocklist path: %s", blocklist_path_.c_str());

    /* Restore any previously blocked IPs from the persistent file.
     * This handles the case where the daemon was restarted but the
     * iptables rules were flushed (e.g., after a system reboot). */
    LoadBlocklist();
}

/* ---------------------------------------------------------------------------
 * Destructor — Clean up syslog
 * ---------------------------------------------------------------------------
 * NOTE: We intentionally do NOT remove iptables rules on shutdown.
 * If the daemon stops, the blocks should remain active for safety.
 * The SOC operator must manually unblock via the Synz Core dashboard
 * or by editing the blocklist file.
 * --------------------------------------------------------------------------- */
SoftwareKillSwitch::~SoftwareKillSwitch() {
    syslog(LOG_INFO, "SynzPhantom: Software KillSwitch shutting down. "
           "Blocked IPs remain active in iptables.");
}

/* ---------------------------------------------------------------------------
 * Activate() — Generic activation (blocks the last known attacker)
 * ---------------------------------------------------------------------------
 * This is the IKillSwitch interface method. In the software version,
 * it sets the active flag but the actual blocking happens in BlockIP()
 * which is called from main.cpp with the specific attacker IP.
 * --------------------------------------------------------------------------- */
void SoftwareKillSwitch::Activate() {
    active_.store(true);
    activation_count_.fetch_add(1);
    syslog(LOG_CRIT, "SynzPhantom: ⚡ SOFTWARE KILL SWITCH ACTIVATED "
           "(activation #%llu)", activation_count_.load());
}

/* ---------------------------------------------------------------------------
 * BlockIP() — Block a specific attacker IP via iptables
 * ---------------------------------------------------------------------------
 * Adds two rules:
 *   1. INPUT chain: blocks packets destined for this machine
 *   2. FORWARD chain: blocks packets being routed through this machine
 *      (important for inline/bridge deployments where Phantom sits
 *       between the network and the target)
 *
 * We use -I (insert at top) instead of -A (append) so our rules take
 * priority over any existing ACCEPT rules.
 * --------------------------------------------------------------------------- */
void SoftwareKillSwitch::BlockIP(const std::string& ip) {
    std::lock_guard<std::mutex> lock(mutex_);

    /* Check if already blocked (idempotent) */
    if (std::find(blocked_ips_.begin(), blocked_ips_.end(), ip) != blocked_ips_.end()) {
        syslog(LOG_INFO, "SynzPhantom: IP %s already blocked, skipping.", ip.c_str());
        return;
    }

    /* Execute firewall commands */
#ifndef _WIN32
    bool ok_input   = ExecuteSystemCommand("iptables -I INPUT -s " + ip + " -j DROP");
    bool ok_forward = ExecuteSystemCommand("iptables -I FORWARD -s " + ip + " -j DROP");
#else
    bool ok_input   = ExecuteSystemCommand("netsh advfirewall firewall add rule name=\"Synz_Block_" + ip + "\" dir=in action=block remoteip=" + ip);
    bool ok_forward = ExecuteSystemCommand("netsh advfirewall firewall add rule name=\"Synz_Block_" + ip + "\" dir=out action=block remoteip=" + ip);
#endif

    if (ok_input && ok_forward) {
        blocked_ips_.push_back(ip);
        SaveBlocklist();

        syslog(LOG_CRIT, "SynzPhantom: 🔴 BLOCKED attacker IP: %s "
               "(Firewall DROP)", ip.c_str());

        std::cout << "╔══════════════════════════════════════════════════╗" << std::endl;
        std::cout << "║  ⚡ SOFTWARE KILL — IP BLOCKED: " << ip << std::endl;
#ifndef _WIN32
        std::cout << "║  iptables -I INPUT -s " << ip << " -j DROP" << std::endl;
#else
        std::cout << "║  netsh advfirewall firewall add rule name=\"Synz_Block_" << ip << "\"" << std::endl;
#endif
        std::cout << "║  Total blocked IPs: " << blocked_ips_.size() << std::endl;
        std::cout << "╚══════════════════════════════════════════════════╝" << std::endl;
    } else {
        syslog(LOG_ERR, "SynzPhantom: FAILED to block IP %s via firewall. "
               "Check permissions (need root/admin).", ip.c_str());
    }
}

/* ---------------------------------------------------------------------------
 * UnblockIP() — Remove the block for a specific IP
 * --------------------------------------------------------------------------- */
void SoftwareKillSwitch::UnblockIP(const std::string& ip) {
    std::lock_guard<std::mutex> lock(mutex_);

    auto it = std::find(blocked_ips_.begin(), blocked_ips_.end(), ip);
    if (it == blocked_ips_.end()) return;

#ifndef _WIN32
    ExecuteSystemCommand("iptables -D INPUT -s " + ip + " -j DROP");
    ExecuteSystemCommand("iptables -D FORWARD -s " + ip + " -j DROP");
#else
    ExecuteSystemCommand("netsh advfirewall firewall delete rule name=\"Synz_Block_" + ip + "\"");
#endif

    blocked_ips_.erase(it);
    SaveBlocklist();

    syslog(LOG_INFO, "SynzPhantom: Unblocked IP: %s", ip.c_str());
}

/* ---------------------------------------------------------------------------
 * Deactivate() — Remove ALL blocks
 * --------------------------------------------------------------------------- */
void SoftwareKillSwitch::Deactivate() {
    std::lock_guard<std::mutex> lock(mutex_);

    for (const auto& ip : blocked_ips_) {
#ifndef _WIN32
        ExecuteSystemCommand("iptables -D INPUT -s " + ip + " -j DROP");
        ExecuteSystemCommand("iptables -D FORWARD -s " + ip + " -j DROP");
#else
        ExecuteSystemCommand("netsh advfirewall firewall delete rule name=\"Synz_Block_" + ip + "\"");
#endif
    }

    blocked_ips_.clear();
    SaveBlocklist();
    active_.store(false);

    syslog(LOG_INFO, "SynzPhantom: All IP blocks removed. KillSwitch deactivated.");
}

bool SoftwareKillSwitch::IsActive() const {
    return active_.load();
}

uint64_t SoftwareKillSwitch::GetActivationCount() const {
    return activation_count_.load();
}

std::vector<std::string> SoftwareKillSwitch::GetBlockedIPs() const {
    std::lock_guard<std::mutex> lock(mutex_);
    return blocked_ips_;
}

/* ---------------------------------------------------------------------------
 * ExecuteIptables() — Run an iptables command
 * ---------------------------------------------------------------------------
 * Uses system() for simplicity. In production, we'd use libiptc or
 * nftables' libnftables for direct kernel netfilter manipulation
 * (avoids fork/exec overhead).
 * --------------------------------------------------------------------------- */
bool SoftwareKillSwitch::ExecuteSystemCommand(const std::string& cmd) {
#ifndef _WIN32
    std::string full_cmd = cmd + " 2>/dev/null";
#else
    std::string full_cmd = cmd + " >nul 2>nul";
#endif
    int ret = system(full_cmd.c_str());
    return (ret == 0);
}

/* ---------------------------------------------------------------------------
 * SaveBlocklist() — Persist blocked IPs to disk
 * ---------------------------------------------------------------------------
 * Simple newline-delimited file. One IP per line.
 * This ensures blocks survive daemon restarts.
 * --------------------------------------------------------------------------- */
void SoftwareKillSwitch::SaveBlocklist() {
    std::ofstream f(blocklist_path_);
    if (!f.is_open()) {
        syslog(LOG_ERR, "SynzPhantom: Cannot write blocklist to %s",
               blocklist_path_.c_str());
        return;
    }
    for (const auto& ip : blocked_ips_) {
        f << ip << "\n";
    }
}

/* ---------------------------------------------------------------------------
 * LoadBlocklist() — Restore blocks from disk on startup
 * ---------------------------------------------------------------------------
 * Reads the blocklist file and re-applies iptables rules for each IP.
 * This handles the case where the system rebooted (flushing iptables)
 * but the blocklist file persisted on disk.
 * --------------------------------------------------------------------------- */
void SoftwareKillSwitch::LoadBlocklist() {
    std::ifstream f(blocklist_path_);
    if (!f.is_open()) return;  /* No previous blocklist — fresh start */

    std::string ip;
    int restored = 0;
    while (std::getline(f, ip)) {
        if (ip.empty()) continue;

        /* Re-apply firewall rules (they may have been flushed on reboot) */
#ifndef _WIN32
        ExecuteSystemCommand("iptables -I INPUT -s " + ip + " -j DROP");
        ExecuteSystemCommand("iptables -I FORWARD -s " + ip + " -j DROP");
#else
        ExecuteSystemCommand("netsh advfirewall firewall add rule name=\"Synz_Block_" + ip + "\" dir=in action=block remoteip=" + ip);
        ExecuteSystemCommand("netsh advfirewall firewall add rule name=\"Synz_Block_" + ip + "\" dir=out action=block remoteip=" + ip);
#endif
        blocked_ips_.push_back(ip);
        restored++;
    }

    if (restored > 0) {
        syslog(LOG_INFO, "SynzPhantom: Restored %d blocked IPs from %s",
               restored, blocklist_path_.c_str());
    }
}
