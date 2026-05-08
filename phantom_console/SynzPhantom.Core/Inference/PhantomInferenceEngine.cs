using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;
using SynzPhantom.Core.Config;
using SynzPhantom.Core.Models;

namespace SynzPhantom.Core.Inference;

/// <summary>
/// ONNX Runtime inference wrapper for the Synz Phantom compressed Critic model.
/// Thread-safe via session locking. Mirrors the C++ InferenceEngine contract.
/// 
/// Input:  float[1, 384] — normalized telemetry vector
/// Output: float anomaly_score (validity_head) + float[16] diagnostic logits (diagnostic_head)
/// </summary>
public sealed class PhantomInferenceEngine : IDisposable
{
    private InferenceSession? _session;
    private readonly object _lock = new();
    private readonly PhantomConfig _config;
    private bool _isLoaded;
    private string? _modelPath;

    // ONNX input/output names — must match the exported model
    private string _inputName = "input";
    private string[] _outputNames = ["anomaly_score", "diagnostic_logits"];

    public bool IsLoaded => _isLoaded;
    public string? ModelPath => _modelPath;
    public string ExecutionProvider { get; private set; } = "CPU";

    public PhantomInferenceEngine(PhantomConfig config)
    {
        _config = config;
    }

    /// <summary>
    /// Load the ONNX model from disk.
    /// Automatically detects available output names from the model metadata.
    /// </summary>
    public void LoadModel(string? modelPath = null)
    {
        lock (_lock)
        {
            _session?.Dispose();
            _modelPath = modelPath ?? _config.OnnxModelPath;

            if (!File.Exists(_modelPath))
                throw new FileNotFoundException($"ONNX model not found: {_modelPath}");

            var options = new SessionOptions();
            options.GraphOptimizationLevel = GraphOptimizationLevel.ORT_ENABLE_ALL;
            options.InterOpNumThreads = 1;
            options.IntraOpNumThreads = Environment.ProcessorCount;

            ExecutionProvider = "CPU";

            _session = new InferenceSession(_modelPath, options);

            // Auto-detect input/output names from the model
            _inputName = _session.InputNames.First();
            _outputNames = _session.OutputNames.ToArray();

            _isLoaded = true;
        }
    }

    /// <summary>
    /// Run inference on a single telemetry event.
    /// Returns a full AnomalyResult with score, diagnostics, and latency.
    /// </summary>
    public AnomalyResult Predict(TelemetryEvent telemetryEvent)
    {
        if (!_isLoaded || _session is null)
            throw new InvalidOperationException("Model not loaded. Call LoadModel() first.");

        var sw = Stopwatch.StartNew();

        // Build input tensor: [1, 384]
        var inputTensor = new DenseTensor<float>(
            telemetryEvent.Features, [1, TelemetryEvent.TelemetryDim]);

        var inputs = new List<NamedOnnxValue>
        {
            NamedOnnxValue.CreateFromTensor(_inputName, inputTensor)
        };

        float anomalyScore;
        float[] diagnosticLogits;

        lock (_lock)
        {
            using var results = _session.Run(inputs);
            var resultList = results.ToList();

            if (resultList.Count >= 2)
            {
                // Dual-output model: validity_head + diagnostic_head
                anomalyScore = resultList[0].AsEnumerable<float>().First();
                diagnosticLogits = resultList[1].AsEnumerable<float>().ToArray();
            }
            else
            {
                // Single-output model (validity only) — provide zero logits
                anomalyScore = resultList[0].AsEnumerable<float>().First();
                diagnosticLogits = new float[SlotDefinitions.SlotCount];
            }
        }

        sw.Stop();

        // Normalize anomaly score to 0-1 range using sigmoid for display purposes
        float normalizedScore = 1.0f / (1.0f + MathF.Exp(-anomalyScore));

        var slots = SlotDefinitions.Decode(diagnosticLogits);

        return new AnomalyResult
        {
            AnomalyScore = normalizedScore,
            DiagnosticLogits = diagnosticLogits,
            Slots = slots,
            SourceEvent = telemetryEvent,
            InferenceTimestamp = DateTime.UtcNow,
            InferenceLatencyMs = sw.Elapsed.TotalMilliseconds,
            IsBlocked = normalizedScore > _config.KillSwitchThreshold,
        };
    }

    /// <summary>
    /// Run inference on raw features without constructing a TelemetryEvent.
    /// </summary>
    public AnomalyResult PredictRaw(float[] features)
    {
        var evt = new TelemetryEvent { Features = features };
        return Predict(evt);
    }

    /// <summary>
    /// Get model metadata: file size, input/output shapes.
    /// </summary>
    public ModelMetadata? GetMetadata()
    {
        if (!_isLoaded || _session is null || _modelPath is null)
            return null;

        var fileInfo = new FileInfo(_modelPath);
        return new ModelMetadata
        {
            FilePath = _modelPath,
            FileSizeBytes = fileInfo.Length,
            LastModified = fileInfo.LastWriteTimeUtc,
            InputNames = _session.InputNames.ToArray(),
            OutputNames = _session.OutputNames.ToArray(),
            ExecutionProvider = ExecutionProvider,
        };
    }

    public void Dispose()
    {
        _session?.Dispose();
        _session = null;
        _isLoaded = false;
    }
}

/// <summary>
/// Metadata about the loaded ONNX model.
/// </summary>
public class ModelMetadata
{
    public string FilePath { get; init; } = "";
    public long FileSizeBytes { get; init; }
    public DateTime LastModified { get; init; }
    public string[] InputNames { get; init; } = [];
    public string[] OutputNames { get; init; } = [];
    public string ExecutionProvider { get; init; } = "CPU";

    public string FileSizeFormatted => FileSizeBytes switch
    {
        < 1024 => $"{FileSizeBytes} B",
        < 1024 * 1024 => $"{FileSizeBytes / 1024.0:F1} KB",
        _ => $"{FileSizeBytes / (1024.0 * 1024.0):F2} MB",
    };
}
