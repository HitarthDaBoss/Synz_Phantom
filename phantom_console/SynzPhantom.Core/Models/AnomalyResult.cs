using SynzPhantom.Core.Inference;

namespace SynzPhantom.Core.Models;

/// <summary>
/// Complete inference result from the Phantom Critic ONNX model.
/// Contains the raw Wasserstein anomaly score, the 16 diagnostic slot logits,
/// and the decoded active slot breakdown.
/// </summary>
public sealed class AnomalyResult
{
    /// <summary>Raw Wasserstein validity score (unbounded, from validity_head).</summary>
    public float AnomalyScore { get; init; }

    /// <summary>16 raw logits from the diagnostic_head (before sigmoid).</summary>
    public float[] DiagnosticLogits { get; init; } = [];

    /// <summary>Decoded slot labels with probabilities and activation state.</summary>
    public DiagnosticSlot[] Slots { get; init; } = [];

    /// <summary>The source telemetry event that produced this result.</summary>
    public TelemetryEvent? SourceEvent { get; init; }

    /// <summary>Timestamp when inference completed.</summary>
    public DateTime InferenceTimestamp { get; init; } = DateTime.UtcNow;

    /// <summary>Inference latency in milliseconds.</summary>
    public double InferenceLatencyMs { get; init; }

    /// <summary>Whether the anomaly score exceeds the kill-switch threshold.</summary>
    public bool IsBlocked { get; init; }

    /// <summary>Active protocol slots (probability > 0.5).</summary>
    public IEnumerable<DiagnosticSlot> ActiveProtocols =>
        Slots.Where(s => s.IsActive && s.Category == "Protocol");

    /// <summary>Active exploit slots (probability > 0.5).</summary>
    public IEnumerable<DiagnosticSlot> ActiveExploits =>
        Slots.Where(s => s.IsActive && s.Category == "Exploit");

    /// <summary>Threat level classification based on anomaly score.</summary>
    public ThreatLevel Threat => AnomalyScore switch
    {
        > 0.95f => ThreatLevel.Critical,
        > 0.7f  => ThreatLevel.High,
        > 0.4f  => ThreatLevel.Medium,
        > 0.2f  => ThreatLevel.Low,
        _       => ThreatLevel.Normal,
    };
}

public enum ThreatLevel
{
    Normal,
    Low,
    Medium,
    High,
    Critical,
}
