using System.Net;

namespace SynzPhantom.Core.Inference;

/// <summary>
/// C# mirror of the C++ TelemetryEvent struct from edge_interceptor/include/common.h.
/// 384 dimensions: 256 for network flow stats, 128 for CPU telemetry.
/// All features are normalized to 0.0–1.0.
/// </summary>
public sealed class TelemetryEvent
{
    public const int TelemetryDim = 384;
    public const int NetworkDim = 256;
    public const int CpuDim = 128;

    public uint SourceIP { get; init; }
    public uint DestIP { get; init; }
    public ushort SourcePort { get; init; }
    public ushort DestPort { get; init; }
    public float[] Features { get; init; } = new float[TelemetryDim];
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;

    /// <summary>
    /// Human-readable source IP string.
    /// </summary>
    public string SourceIPString => new IPAddress(BitConverter.GetBytes(SourceIP)).ToString();

    /// <summary>
    /// Human-readable destination IP string.
    /// </summary>
    public string DestIPString => new IPAddress(BitConverter.GetBytes(DestIP)).ToString();
}
