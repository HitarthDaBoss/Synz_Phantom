using SynzPhantom.Core.Models;

namespace SynzPhantom.Core.Persistence.Entities;

/// <summary>
/// Per-tenant alert notification rule.
/// Defines when and how to send alerts based on threat level and slot filters.
/// </summary>
public class AlertRuleEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }

    /// <summary>Human-readable name — "Critical to Discord", "All threats to Syslog".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Alert delivery channel type.</summary>
    public AlertChannelType Channel { get; set; } = AlertChannelType.Webhook;

    /// <summary>Channel-specific endpoint (webhook URL, email address, syslog host:port).</summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>Minimum threat level to trigger this rule.</summary>
    public ThreatLevel MinThreatLevel { get; set; } = ThreatLevel.High;

    /// <summary>
    /// Optional slot filter — only fire if one of these slots is active.
    /// Comma-separated slot names, e.g. "DoS/DDoS,PortScan". Empty = all slots.
    /// </summary>
    public string? SlotFilter { get; set; }

    /// <summary>Whether this rule is active.</summary>
    public bool IsEnabled { get; set; } = true;

    /// <summary>Minimum seconds between alerts for this rule (anti-spam).</summary>
    public int CooldownSeconds { get; set; } = 300;

    /// <summary>HMAC secret for webhook signature verification (webhook channel only).</summary>
    public string? WebhookSecret { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    // Navigation
    public ICollection<AlertHistoryEntity> History { get; set; } = [];
}

/// <summary>
/// Supported alert delivery channel types.
/// </summary>
public enum AlertChannelType
{
    Discord,
    Email,
    Syslog,
    Webhook,
    MsTeams,
}
