namespace SynzPhantom.Core.Identity;

/// <summary>
/// Immutable append-only audit log entry.
/// Records every mutating action for enterprise compliance.
/// </summary>
public class AuditLogEntity
{
    public long Id { get; set; }
    public Guid TenantId { get; set; }

    /// <summary>User or API key that performed the action (null for system actions).</summary>
    public Guid? ActorId { get; set; }

    /// <summary>Type of actor: User, ApiKey, or System.</summary>
    public ActorType ActorType { get; set; } = ActorType.System;

    /// <summary>Action identifier — "sensor.registered", "alert_rule.created", "user.login".</summary>
    public string Action { get; set; } = string.Empty;

    /// <summary>Type of resource affected — "Sensor", "AlertRule", "User".</summary>
    public string ResourceType { get; set; } = string.Empty;

    /// <summary>ID of the affected resource.</summary>
    public string? ResourceId { get; set; }

    /// <summary>JSON blob with before/after state and request metadata.</summary>
    public string? DetailsJson { get; set; }

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    /// <summary>IP address of the request origin.</summary>
    public string? IpAddress { get; set; }
}

public enum ActorType
{
    System,
    User,
    ApiKey,
}
