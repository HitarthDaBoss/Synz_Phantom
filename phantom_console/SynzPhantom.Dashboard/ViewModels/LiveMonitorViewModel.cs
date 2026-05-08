using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SynzPhantom.Core.Config;
using SynzPhantom.Core.Data;
using SynzPhantom.Core.Inference;
using SynzPhantom.Core.Models;
using System.Windows;
using System.Windows.Threading;

namespace SynzPhantom.Dashboard.ViewModels;

/// <summary>
/// ViewModel for the Live Monitor view.
/// Manages the simulated packet feed, inference engine, and real-time event log.
/// </summary>
public partial class LiveMonitorViewModel : ObservableObject
{
    private readonly PhantomConfig _config;
    private readonly SimulatedPacketFeed _feed;
    private PhantomInferenceEngine? _engine;
    private readonly Dispatcher _dispatcher;

    /// <summary>Event raised for each inference result — used to forward to DiagnosticsVM.</summary>
    public event Action<AnomalyResult>? OnResultReceived;

    // ── Observable Properties ──────────────────────────────────────────
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private float _currentScore;
    [ObservableProperty] private string _currentScoreText = "0.00";
    [ObservableProperty] private string _threatLevelText = "IDLE";
    [ObservableProperty] private ThreatLevel _currentThreatLevel = ThreatLevel.Normal;
    [ObservableProperty] private double _inferenceLatencyMs;
    [ObservableProperty] private int _totalEvents;
    [ObservableProperty] private int _blockedEvents;
    [ObservableProperty] private int _eventsPerSecond;
    [ObservableProperty] private bool _modelLoaded;
    [ObservableProperty] private string _modelStatusText = "No model loaded";
    [ObservableProperty] private string _activeSlotsSummary = "";

    /// <summary>Rolling score timeline data (timestamp, score).</summary>
    public ObservableCollection<ScorePoint> ScoreTimeline { get; } = [];

    /// <summary>Event log — most recent events first.</summary>
    public ObservableCollection<EventLogEntry> EventLog { get; } = [];

    /// <summary>Currently active diagnostic slots.</summary>
    public ObservableCollection<string> ActiveSlots { get; } = [];

    // EPS tracking
    private int _epsCounter;
    private readonly DispatcherTimer _epsTimer;

    public LiveMonitorViewModel(PhantomConfig config)
    {
        _config = config;
        _feed = new SimulatedPacketFeed(config);
        _feed.OnTelemetryReceived += OnTelemetryEvent;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        _epsTimer = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
        {
            Interval = TimeSpan.FromSeconds(1)
        };
        _epsTimer.Tick += (_, _) =>
        {
            EventsPerSecond = _epsCounter;
            _epsCounter = 0;
        };
    }

    [RelayCommand]
    private void Start()
    {
        if (IsRunning) return;

        // Try to load model — if it fails, run in demo mode (score simulation only)
        if (_engine is null)
        {
            try
            {
                _engine = new PhantomInferenceEngine(_config);
                _engine.LoadModel();
                ModelLoaded = true;
                ModelStatusText = $"Model loaded: {_config.OnnxModelPath}";
            }
            catch
            {
                ModelLoaded = false;
                ModelStatusText = "Demo mode — no ONNX model (using simulated scores)";
            }
        }

        IsRunning = true;
        ThreatLevelText = "MONITORING";
        _feed.Start();
        _epsTimer.Start();
    }

    [RelayCommand]
    private void Stop()
    {
        IsRunning = false;
        ThreatLevelText = "STOPPED";
        _feed.Stop();
        _epsTimer.Stop();
        EventsPerSecond = 0;
    }

    private void OnTelemetryEvent(TelemetryEvent evt)
    {
        AnomalyResult result;

        if (_engine is not null && ModelLoaded)
        {
            try
            {
                result = _engine.Predict(evt);
            }
            catch
            {
                result = SimulateResult(evt);
            }
        }
        else
        {
            result = SimulateResult(evt);
        }

        _dispatcher.BeginInvoke(() =>
        {
            // Update current score
            CurrentScore = result.AnomalyScore;
            CurrentScoreText = result.AnomalyScore.ToString("F2");
            CurrentThreatLevel = result.Threat;
            ThreatLevelText = result.Threat.ToString().ToUpperInvariant();
            InferenceLatencyMs = result.InferenceLatencyMs;
            TotalEvents++;
            _epsCounter++;

            if (result.IsBlocked)
                BlockedEvents++;

            // Update timeline
            ScoreTimeline.Add(new ScorePoint(DateTime.Now, result.AnomalyScore));
            while (ScoreTimeline.Count > 300)
                ScoreTimeline.RemoveAt(0);

            // Update event log
            var entry = new EventLogEntry
            {
                Timestamp = DateTime.Now,
                SourceIP = evt.SourceIPString,
                DestPort = evt.DestPort,
                Score = result.AnomalyScore,
                Threat = result.Threat,
                IsBlocked = result.IsBlocked,
                ActiveSlots = string.Join(", ",
                    result.Slots.Where(s => s.IsActive).Select(s => s.Name)),
            };

            EventLog.Insert(0, entry);
            while (EventLog.Count > _config.MaxEventLogSize)
                EventLog.RemoveAt(EventLog.Count - 1);

            // Update active slots
            ActiveSlots.Clear();
            foreach (var slot in result.Slots.Where(s => s.IsActive))
                ActiveSlots.Add(slot.Name);

            ActiveSlotsSummary = ActiveSlots.Count > 0
                ? string.Join(" · ", ActiveSlots)
                : "None";

            // Forward to diagnostics
            OnResultReceived?.Invoke(result);
        });
    }

    /// <summary>
    /// Simulates an inference result when no ONNX model is available.
    /// Uses feature magnitude as a proxy for anomaly score.
    /// </summary>
    private AnomalyResult SimulateResult(TelemetryEvent evt)
    {
        var rng = Random.Shared;

        // Use average feature intensity as base score
        float avgFeature = evt.Features.Average();
        float score = Math.Clamp(avgFeature + (float)(rng.NextDouble() * 0.1 - 0.05), 0f, 1f);

        // Generate simulated diagnostic logits based on feature intensity
        var logits = new float[SlotDefinitions.SlotCount];
        for (int i = 0; i < SlotDefinitions.SlotCount; i++)
        {
            // Protocol slots: based on port patterns
            if (i < 8)
                logits[i] = (float)(rng.NextDouble() * 2 - 1) + (score > 0.5f ? 0.5f : -0.5f);
            else
                logits[i] = (float)(rng.NextDouble() * 2 - 1) + (score > 0.7f ? 1.5f : -1.0f);
        }

        // Activate common protocol based on destination port
        int protocolIdx = evt.DestPort switch
        {
            80 or 8080 => 4,   // HTTP
            443 => 5,           // HTTPS
            22 => 6,            // SSH
            53 => 3,            // DNS
            502 => 7,           // Modbus
            _ => 0,             // TCP default
        };
        logits[protocolIdx] = 2.0f; // Strong activation

        var slots = SlotDefinitions.Decode(logits);

        return new AnomalyResult
        {
            AnomalyScore = score,
            DiagnosticLogits = logits,
            Slots = slots,
            SourceEvent = evt,
            InferenceTimestamp = DateTime.UtcNow,
            InferenceLatencyMs = rng.NextDouble() * 1.5 + 0.2,
            IsBlocked = score > _config.KillSwitchThreshold,
        };
    }

    public void Cleanup()
    {
        _feed.Stop();
        _feed.Dispose();
        _engine?.Dispose();
        _epsTimer.Stop();
    }
}

// ── Supporting Types ─────────────────────────────────────────────────

public record ScorePoint(DateTime Timestamp, float Score);

public class EventLogEntry
{
    public DateTime Timestamp { get; init; }
    public string SourceIP { get; init; } = "";
    public ushort DestPort { get; init; }
    public float Score { get; init; }
    public ThreatLevel Threat { get; init; }
    public bool IsBlocked { get; init; }
    public string ActiveSlots { get; init; } = "";

    public string TimeString => Timestamp.ToString("HH:mm:ss.ff");
    public string ScoreString => Score.ToString("F2");
    public string StatusString => IsBlocked ? "✗ BLOCKED" : "✓ OK";
}
