namespace SynzPhantom.Core.Persistence.Entities;

/// <summary>
/// Record of a sent (or attempted) alert notification.
/// Provides an audit trail for alert delivery.
/// </summary>
public class AlertHistoryEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid AlertRuleId { get; set; }
    public Guid ThreatEventId { get; set; }

    /// <summary>Channel type used for this delivery.</summary>
    public AlertChannelType Channel { get; set; }

    /// <summary>Delivery status.</summary>
    public AlertDeliveryStatus Status { get; set; } = AlertDeliveryStatus.Pending;

    /// <summary>Error message if delivery failed.</summary>
    public string? ErrorMessage { get; set; }

    public DateTime SentAt { get; set; } = DateTime.UtcNow;

    /// <summary>How long the delivery took (ms).</summary>
    public double DeliveryLatencyMs { get; set; }

    // Navigation
    public AlertRuleEntity? AlertRule { get; set; }
    public ThreatEventEntity? ThreatEvent { get; set; }
}

public enum AlertDeliveryStatus
{
    Pending,
    Sent,
    Failed,
    Suppressed,  // Skipped due to cooldown/dedup
}
