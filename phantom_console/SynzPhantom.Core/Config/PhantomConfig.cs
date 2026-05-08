namespace SynzPhantom.Core.Config;

/// <summary>
/// Central configuration for the Phantom Console.
/// Default paths are relative to the project root.
/// </summary>
public class PhantomConfig
{
    /// <summary>Path to the exported ONNX model from the Compression Engine.</summary>
    public string OnnxModelPath { get; set; } = @".\synz_phantom.onnx";

    /// <summary>Path to the training loss CSV from the QGAN Factory.</summary>
    public string TrainingCsvPath { get; set; } = @".\results_phantom\training_loss_history.csv";

    /// <summary>
    /// Kill-switch threshold — matches the C++ edge interceptor (main.cpp line 44).
    /// Anomaly scores above this trigger a block action.
    /// </summary>
    public float KillSwitchThreshold { get; set; } = 0.95f;

    /// <summary>Rate at which the simulated packet feed generates events (Hz).</summary>
    public int SimulatedFeedRateHz { get; set; } = 10;

    /// <summary>Maximum number of events to keep in the event log UI.</summary>
    public int MaxEventLogSize { get; set; } = 500;

    /// <summary>Number of seconds of history to show on the rolling timeline.</summary>
    public int TimelineWindowSeconds { get; set; } = 60;

    /// <summary>Whether to attempt CUDA GPU acceleration for ONNX inference.</summary>
    public bool UseCudaProvider { get; set; } = false;
}
