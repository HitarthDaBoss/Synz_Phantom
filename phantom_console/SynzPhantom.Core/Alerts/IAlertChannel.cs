using SynzPhantom.Core.Models;
using SynzPhantom.Core.Persistence.Entities;

namespace SynzPhantom.Core.Alerts;

/// <summary>
/// Payload sent to alert channels.
/// Contains all relevant threat data for display in notifications.
/// </summary>
public class AlertPayload
{
    public Guid TenantId { get; init; }
    public string TenantName { get; init; } = string.Empty;

    /// <summary>The threat event that triggered this alert.</summary>
    public ThreatEventEntity Event { get; init; } = null!;

    /// <summary>Sensor that detected the threat.</summary>
    public string SensorName { get; init; } = "Unknown";

    /// <summary>Active diagnostic slot names.</summary>
    public string[] ActiveSlots { get; init; } = [];

    /// <summary>Human-readable summary line.</summary>
    public string Summary => $"[{Event.ThreatLevel}] {Event.SourceIP}:{Event.DestPort} — " +
                             $"Score: {Event.AnomalyScore:P0}, Slots: [{string.Join(", ", ActiveSlots)}]" +
                             (Event.IsBlocked ? " [BLOCKED]" : "");

    /// <summary>Color for embeds (Discord, Teams) based on threat level.</summary>
    public int EmbedColor => Event.ThreatLevel switch
    {
        ThreatLevel.Critical => 0xFF0040,  // Red
        ThreatLevel.High     => 0xFF8800,  // Orange
        ThreatLevel.Medium   => 0xFFCC00,  // Amber
        ThreatLevel.Low      => 0x00D4FF,  // Cyan
        _                    => 0x44FF44,  // Green
    };
}

/// <summary>
/// Result of an alert delivery attempt.
/// </summary>
public record AlertDeliveryResult(bool Success, string? ErrorMessage = null, double LatencyMs = 0);

/// <summary>
/// Interface for alert delivery channels.
/// Each channel type implements its own delivery mechanism.
/// </summary>
public interface IAlertChannel
{
    /// <summary>Channel type identifier — "Discord", "Email", "Syslog", etc.</summary>
    string ChannelType { get; }

    /// <summary>Send an alert to the configured endpoint.</summary>
    Task<AlertDeliveryResult> SendAsync(AlertPayload payload, AlertRuleEntity rule);
}
