using SynzPhantom.Core.Models;

namespace SynzPhantom.Core.Persistence.Entities;

/// <summary>
/// Database entity for a single inference result.
/// Maps from the in-memory AnomalyResult + TelemetryEvent for persistent storage.
/// </summary>
public class ThreatEventEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }
    public Guid SensorId { get; set; }

    public DateTime Timestamp { get; set; } = DateTime.UtcNow;

    /// <summary>Source IP address string (e.g. "10.45.200.12").</summary>
    public string SourceIP { get; set; } = string.Empty;

    public int DestPort { get; set; }

    /// <summary>Wasserstein anomaly score (0.0–1.0 normalized).</summary>
    public float AnomalyScore { get; set; }

    /// <summary>Classified threat level from the anomaly score.</summary>
    public ThreatLevel ThreatLevel { get; set; } = ThreatLevel.Normal;

    /// <summary>JSON array of active slot names — ["TCP", "DoS"].</summary>
    public string ActiveSlotsJson { get; set; } = "[]";

    /// <summary>Raw 16-dim diagnostic logits (serialized as comma-separated floats).</summary>
    public string? DiagnosticLogitsStr { get; set; }

    /// <summary>Whether the kill-switch blocked this connection.</summary>
    public bool IsBlocked { get; set; }

    /// <summary>Inference latency in milliseconds.</summary>
    public double InferenceLatencyMs { get; set; }

    // Analyst annotations
    /// <summary>User who acknowledged/reviewed this event.</summary>
    public Guid? AcknowledgedBy { get; set; }
    public DateTime? AcknowledgedAt { get; set; }
    public string? Notes { get; set; }

    // Navigation
    public SensorEntity? Sensor { get; set; }
}
