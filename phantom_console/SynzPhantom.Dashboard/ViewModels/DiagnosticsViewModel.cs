using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using SynzPhantom.Core.Models;

namespace SynzPhantom.Dashboard.ViewModels;

/// <summary>
/// ViewModel for the Diagnostics view.
/// Aggregates diagnostic slot probabilities from recent inference results
/// for radar chart and bar chart display.
/// </summary>
public partial class DiagnosticsViewModel : ObservableObject
{
    private readonly List<AnomalyResult> _recentResults = [];
    private const int MaxHistory = 100;

    // ── Observable Properties ──────────────────────────────────────────
    [ObservableProperty] private int _totalAnalyzed;
    [ObservableProperty] private string _aggregationMode = "Last 10";

    /// <summary>Per-slot average probabilities for chart display.</summary>
    public ObservableCollection<SlotBarEntry> SlotBars { get; } = [];

    /// <summary>Active protocol slots summary.</summary>
    public ObservableCollection<string> ActiveProtocols { get; } = [];

    /// <summary>Active exploit slots summary.</summary>
    public ObservableCollection<string> ActiveExploits { get; } = [];

    /// <summary>Per-slot radar values (0.0 to 1.0).</summary>
    public ObservableCollection<RadarPoint> RadarData { get; } = [];

    public DiagnosticsViewModel()
    {
        // Initialize with all 16 slots at zero
        for (int i = 0; i < SlotDefinitions.SlotCount; i++)
        {
            var def = SlotDefinitions.All[i];
            SlotBars.Add(new SlotBarEntry(i, def.Name, def.Category, 0f));
            RadarData.Add(new RadarPoint(def.Name, 0));
        }
    }

    /// <summary>
    /// Add a new inference result and update aggregated views.
    /// </summary>
    public void AddResult(AnomalyResult result)
    {
        _recentResults.Add(result);
        if (_recentResults.Count > MaxHistory)
            _recentResults.RemoveAt(0);

        TotalAnalyzed++;
        UpdateAggregation();
    }

    public void SetAggregation(string mode)
    {
        AggregationMode = mode;
        UpdateAggregation();
    }

    private void UpdateAggregation()
    {
        if (_recentResults.Count == 0) return;

        int count = AggregationMode switch
        {
            "Last Event" => 1,
            "Last 10" => 10,
            "Last 100" => 100,
            "All Time" => _recentResults.Count,
            _ => 10,
        };

        var subset = _recentResults.TakeLast(Math.Min(count, _recentResults.Count)).ToList();

        // Calculate average probabilities across the subset
        var avgProbs = new float[SlotDefinitions.SlotCount];
        foreach (var result in subset)
        {
            for (int i = 0; i < SlotDefinitions.SlotCount && i < result.Slots.Length; i++)
                avgProbs[i] += result.Slots[i].Probability;
        }
        for (int i = 0; i < SlotDefinitions.SlotCount; i++)
            avgProbs[i] /= subset.Count;

        // Update bar chart
        SlotBars.Clear();
        ActiveProtocols.Clear();
        ActiveExploits.Clear();

        for (int i = 0; i < SlotDefinitions.SlotCount; i++)
        {
            var def = SlotDefinitions.All[i];
            SlotBars.Add(new SlotBarEntry(i, def.Name, def.Category, avgProbs[i]));

            if (i < RadarData.Count)
                RadarData[i] = new RadarPoint(def.Name, avgProbs[i]);

            if (avgProbs[i] > SlotDefinitions.ActivationThreshold)
            {
                if (def.Category == "Protocol")
                    ActiveProtocols.Add($"{def.Name} ({avgProbs[i]:P0})");
                else
                    ActiveExploits.Add($"{def.Name} ({avgProbs[i]:P0})");
            }
        }
    }
}

public record SlotBarEntry(int Index, string Name, string Category, float Probability)
{
    public double BarWidth => Probability * 200; // Scale for display
    public string ProbabilityText => Probability.ToString("F2");
    public bool IsExploit => Category == "Exploit";
}

public record RadarPoint(string Label, double Value);
