using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SynzPhantom.Core.Config;
using SynzPhantom.Core.Data;
using SynzPhantom.Core.Models;
using System.Windows;
using System.Windows.Threading;

namespace SynzPhantom.Dashboard.ViewModels;

/// <summary>
/// ViewModel for the Training Curves view.
/// Loads and displays training_loss_history.csv with live auto-reload.
/// Mirrors the 2×2 chart grid from qgan_factory/evaluation/visualize.py.
/// </summary>
public partial class TrainingViewModel : ObservableObject
{
    private readonly PhantomConfig _config;
    private TrainingHistoryParser? _parser;
    private readonly Dispatcher _dispatcher;

    // ── Observable Properties ──────────────────────────────────────────
    [ObservableProperty] private bool _isLoaded;
    [ObservableProperty] private bool _isWatching;
    [ObservableProperty] private int _totalEpochs;
    [ObservableProperty] private string _statusText = "No CSV loaded";
    [ObservableProperty] private double _bestWasserstein = double.MaxValue;
    [ObservableProperty] private double _latestDLoss;
    [ObservableProperty] private double _latestGLoss;

    /// <summary>Wasserstein distance per epoch.</summary>
    public ObservableCollection<ChartPoint> WassersteinSeries { get; } = [];

    /// <summary>Critic (D) loss per epoch.</summary>
    public ObservableCollection<ChartPoint> CriticLossSeries { get; } = [];

    /// <summary>Generator (G) loss per epoch.</summary>
    public ObservableCollection<ChartPoint> GeneratorLossSeries { get; } = [];

    /// <summary>Diagnostic classification loss on real data.</summary>
    public ObservableCollection<ChartPoint> DiagRealSeries { get; } = [];

    /// <summary>Diagnostic classification loss on fake data.</summary>
    public ObservableCollection<ChartPoint> DiagFakeSeries { get; } = [];

    /// <summary>Network structure MSE loss.</summary>
    public ObservableCollection<ChartPoint> NetworkMseSeries { get; } = [];

    public TrainingViewModel(PhantomConfig config)
    {
        _config = config;
        _dispatcher = Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;
    }

    [RelayCommand]
    private void LoadCsv(string? path = null)
    {
        var csvPath = path ?? _config.TrainingCsvPath;

        _parser?.Dispose();
        _parser = new TrainingHistoryParser(csvPath);

        if (!_parser.FileExists)
        {
            StatusText = $"CSV not found: {csvPath}";
            IsLoaded = false;
            return;
        }

        var epochs = _parser.Parse();
        UpdateCharts(epochs);

        StatusText = $"Loaded {epochs.Count} epochs from {System.IO.Path.GetFileName(csvPath)}";
        IsLoaded = true;
    }

    [RelayCommand]
    private void ToggleWatch()
    {
        if (_parser is null)
        {
            LoadCsv();
            if (_parser is null) return;
        }

        if (IsWatching)
        {
            _parser.StopWatching();
            IsWatching = false;
            StatusText = StatusText.Replace(" ↻", "");
        }
        else
        {
            _parser.OnDataUpdated += OnCsvUpdated;
            _parser.StartWatching();
            IsWatching = true;
            StatusText += " ↻";
        }
    }

    private void OnCsvUpdated(List<TrainingEpoch> epochs)
    {
        _dispatcher.BeginInvoke(() => UpdateCharts(epochs));
    }

    private void UpdateCharts(List<TrainingEpoch> epochs)
    {
        WassersteinSeries.Clear();
        CriticLossSeries.Clear();
        GeneratorLossSeries.Clear();
        DiagRealSeries.Clear();
        DiagFakeSeries.Clear();
        NetworkMseSeries.Clear();

        BestWasserstein = double.MaxValue;

        foreach (var e in epochs)
        {
            WassersteinSeries.Add(new ChartPoint(e.Epoch, e.Wasserstein));
            CriticLossSeries.Add(new ChartPoint(e.Epoch, e.DLoss));
            GeneratorLossSeries.Add(new ChartPoint(e.Epoch, e.TotalGLoss));
            DiagRealSeries.Add(new ChartPoint(e.Epoch, e.DiagnosticReal));
            DiagFakeSeries.Add(new ChartPoint(e.Epoch, e.DiagnosticFake));
            NetworkMseSeries.Add(new ChartPoint(e.Epoch, e.NetworkLoss));

            if (e.Wasserstein < BestWasserstein)
                BestWasserstein = e.Wasserstein;
        }

        TotalEpochs = epochs.Count;

        if (epochs.Count > 0)
        {
            var last = epochs[^1];
            LatestDLoss = last.DLoss;
            LatestGLoss = last.TotalGLoss;
        }
    }

    public void Cleanup()
    {
        _parser?.Dispose();
    }
}

public record ChartPoint(double X, double Y);
