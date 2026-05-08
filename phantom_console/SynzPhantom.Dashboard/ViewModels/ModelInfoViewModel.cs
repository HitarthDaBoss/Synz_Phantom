using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SynzPhantom.Core.Config;
using SynzPhantom.Core.Inference;

namespace SynzPhantom.Dashboard.ViewModels;

/// <summary>
/// ViewModel for the Model Info view.
/// Displays ONNX model metadata, file info, and architecture summary.
/// </summary>
public partial class ModelInfoViewModel : ObservableObject
{
    private readonly PhantomConfig _config;

    // ── Observable Properties ──────────────────────────────────────────
    [ObservableProperty] private bool _isLoaded;
    [ObservableProperty] private string _filePath = "Not loaded";
    [ObservableProperty] private string _fileSize = "—";
    [ObservableProperty] private string _lastModified = "—";
    [ObservableProperty] private string _inputNames = "—";
    [ObservableProperty] private string _outputNames = "—";
    [ObservableProperty] private string _executionProvider = "CPU";
    [ObservableProperty] private string _statusText = "No model loaded";
    [ObservableProperty] private string _architectureSummary = "";

    public ModelInfoViewModel(PhantomConfig config)
    {
        _config = config;

        ArchitectureSummary = """
            ┌──────────────────────────────────────────────────────────┐
            │                 SYNZ PHANTOM PIPELINE                    │
            │                                                          │
            │  ① QGAN Factory ──► ② Compression Engine ──► ③ Edge     │
            │     (Python)           (Python/TensorLy)       (C++)     │
            │                                                          │
            │  Split-Head            TT-SVD Decomp         ONNX RT    │
            │  PQWGAN + Critic       rank=(16,16)          Inference  │
            │  6-qubit PQC           91% reduction         + KillSw   │
            │                                                          │
            │  Input:  384-dim telemetry (256 network + 128 CPU)      │
            │  Output: anomaly_score (float) + 16 diagnostic logits   │
            │                                                          │
            │  Label Slots: 8 protocol + 8 exploit categories         │
            │  Threshold:   0.95 (kill-switch activation)             │
            └──────────────────────────────────────────────────────────┘
            """;
    }

    [RelayCommand]
    private void LoadModelInfo()
    {
        try
        {
            using var engine = new PhantomInferenceEngine(_config);
            engine.LoadModel();

            var meta = engine.GetMetadata();
            if (meta is null)
            {
                StatusText = "Failed to read model metadata";
                return;
            }

            FilePath = meta.FilePath;
            FileSize = meta.FileSizeFormatted;
            LastModified = meta.LastModified.ToString("yyyy-MM-dd HH:mm:ss UTC");
            InputNames = string.Join(", ", meta.InputNames);
            OutputNames = string.Join(", ", meta.OutputNames);
            ExecutionProvider = meta.ExecutionProvider;
            IsLoaded = true;
            StatusText = "Model metadata loaded successfully";
        }
        catch (Exception ex)
        {
            StatusText = $"Error: {ex.Message}";
            IsLoaded = false;
        }
    }
}
