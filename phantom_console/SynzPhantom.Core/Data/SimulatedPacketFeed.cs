using System.Reactive.Linq;
using SynzPhantom.Core.Config;
using SynzPhantom.Core.Inference;

namespace SynzPhantom.Core.Data;

/// <summary>
/// Demo-mode telemetry generator that produces realistic TelemetryEvent objects
/// at a configurable rate. Uses realistic distributions:
///   - 70% benign baseline (low anomaly features, common protocols)
///   - 20% suspicious (elevated features, mixed protocols)
///   - 10% hostile (high-intensity anomaly features, exploit slots active)
/// 
/// Exposes IObservable&lt;TelemetryEvent&gt; for reactive subscription.
/// </summary>
public sealed class SimulatedPacketFeed : IDisposable
{
    private readonly PhantomConfig _config;
    private readonly Random _rng = new();
    private IDisposable? _subscription;
    private bool _running;

    /// <summary>Raised for each generated telemetry event.</summary>
    public event Action<TelemetryEvent>? OnTelemetryReceived;

    public bool IsRunning => _running;

    public SimulatedPacketFeed(PhantomConfig config)
    {
        _config = config;
    }

    /// <summary>
    /// Start generating simulated telemetry events.
    /// </summary>
    public void Start()
    {
        if (_running) return;
        _running = true;

        var interval = TimeSpan.FromMilliseconds(1000.0 / _config.SimulatedFeedRateHz);

        _subscription = Observable
            .Interval(interval)
            .Subscribe(_ =>
            {
                var evt = GenerateEvent();
                OnTelemetryReceived?.Invoke(evt);
            });
    }

    /// <summary>
    /// Stop generating events.
    /// </summary>
    public void Stop()
    {
        _running = false;
        _subscription?.Dispose();
        _subscription = null;
    }

    /// <summary>
    /// Generate a single telemetry event with realistic feature distributions.
    /// </summary>
    public TelemetryEvent GenerateEvent()
    {
        double roll = _rng.NextDouble();
        EventProfile profile;

        if (roll < 0.70)
            profile = EventProfile.Benign;
        else if (roll < 0.90)
            profile = EventProfile.Suspicious;
        else
            profile = EventProfile.Hostile;

        var features = new float[TelemetryEvent.TelemetryDim];

        switch (profile)
        {
            case EventProfile.Benign:
                // Low, smooth features — normal traffic
                for (int i = 0; i < TelemetryEvent.NetworkDim; i++)
                    features[i] = (float)(_rng.NextDouble() * 0.25 + 0.05);
                for (int i = TelemetryEvent.NetworkDim; i < TelemetryEvent.TelemetryDim; i++)
                    features[i] = (float)(_rng.NextDouble() * 0.15 + 0.02);
                break;

            case EventProfile.Suspicious:
                // Elevated network features, moderate CPU
                for (int i = 0; i < TelemetryEvent.NetworkDim; i++)
                    features[i] = (float)(_rng.NextDouble() * 0.5 + 0.25);
                for (int i = TelemetryEvent.NetworkDim; i < TelemetryEvent.TelemetryDim; i++)
                    features[i] = (float)(_rng.NextDouble() * 0.4 + 0.1);
                // Spike a few random features to simulate anomalous behavior
                for (int j = 0; j < 8; j++)
                {
                    int idx = _rng.Next(TelemetryEvent.TelemetryDim);
                    features[idx] = (float)(_rng.NextDouble() * 0.3 + 0.6);
                }
                break;

            case EventProfile.Hostile:
                // High network features, spiked CPU, clear attack signature
                for (int i = 0; i < TelemetryEvent.NetworkDim; i++)
                    features[i] = (float)(_rng.NextDouble() * 0.35 + 0.55);
                for (int i = TelemetryEvent.NetworkDim; i < TelemetryEvent.TelemetryDim; i++)
                    features[i] = (float)(_rng.NextDouble() * 0.3 + 0.5);
                // Strong spike pattern
                for (int j = 0; j < 20; j++)
                {
                    int idx = _rng.Next(TelemetryEvent.TelemetryDim);
                    features[idx] = (float)(_rng.NextDouble() * 0.1 + 0.9);
                }
                break;
        }

        return new TelemetryEvent
        {
            SourceIP = GenerateIP(profile),
            DestIP = GenerateIP(EventProfile.Benign),
            SourcePort = (ushort)_rng.Next(1024, 65535),
            DestPort = profile == EventProfile.Hostile
                ? PickAttackPort()
                : PickCommonPort(),
            Features = features,
            Timestamp = DateTime.UtcNow,
        };
    }

    private uint GenerateIP(EventProfile profile)
    {
        // Generate IPs in private ranges
        byte a = 10;
        byte b = (byte)_rng.Next(0, 255);
        byte c = (byte)(profile == EventProfile.Hostile ? _rng.Next(200, 255) : _rng.Next(0, 50));
        byte d = (byte)_rng.Next(1, 254);
        return (uint)(a | (b << 8) | (c << 16) | (d << 24));
    }

    private ushort PickCommonPort()
    {
        ushort[] common = [80, 443, 8080, 22, 53, 3306, 5432];
        return common[_rng.Next(common.Length)];
    }

    private ushort PickAttackPort()
    {
        ushort[] attack = [4444, 5555, 31337, 8888, 502, 1337, 6667];
        return attack[_rng.Next(attack.Length)];
    }

    private enum EventProfile { Benign, Suspicious, Hostile }

    public void Dispose() => Stop();
}
