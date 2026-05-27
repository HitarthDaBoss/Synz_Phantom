namespace SynzPhantom.Core.Persistence.Entities;

/// <summary>
/// Registered edge interceptor sensor at a customer site.
/// Tracks health via heartbeat, model version, and event throughput.
/// </summary>
public class SensorEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }

    /// <summary>Human-readable name — "HQ Firewall Sensor", "Branch Office #3".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Physical or logical location — "Building A, Rack 12".</summary>
    public string? Location { get; set; }

    /// <summary>ONNX model version deployed on this sensor.</summary>
    public string? ModelVersion { get; set; }

    /// <summary>Last heartbeat timestamp — stale if > 2 minutes ago.</summary>
    public DateTime? LastHeartbeat { get; set; }

    /// <summary>Sensor operational status.</summary>
    public SensorStatus Status { get; set; } = SensorStatus.Pending;

    /// <summary>Total events processed by this sensor.</summary>
    public long TotalEventsProcessed { get; set; }

    /// <summary>Total threats detected by this sensor.</summary>
    public long TotalThreatsDetected { get; set; }

    /// <summary>Total connections blocked by this sensor.</summary>
    public long TotalBlocked { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>IP address of the sensor (from last heartbeat).</summary>
    public string? IpAddress { get; set; }

    /// <summary>The type of the sensor — hardware (Intercept) vs. software (Prism).</summary>
    public SensorType SensorType { get; set; } = SensorType.SynzIntercept;

    // Navigation
    public ICollection<ThreatEventEntity> Events { get; set; } = [];
}

public enum SensorType
{
    /// <summary>B2B Hardware Appliance (Edge Interceptor).</summary>
    SynzIntercept,

    /// <summary>Consumer Endpoint Agent (CDR Engine).</summary>
    SynzPrism
}

public enum SensorStatus
{
    /// <summary>Registered but not yet seen a heartbeat.</summary>
    Pending,

    /// <summary>Actively sending heartbeats (last < 2 min ago).</summary>
    Online,

    /// <summary>Heartbeat missed (last 2–10 min ago).</summary>
    Stale,

    /// <summary>No heartbeat for > 10 minutes.</summary>
    Offline,

    /// <summary>Manually decommissioned by admin.</summary>
    Decommissioned,
}
