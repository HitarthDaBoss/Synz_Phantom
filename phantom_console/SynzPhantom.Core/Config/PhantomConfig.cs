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

    // ═══════════════════════════════════════════
    // B2B API Connection (for remote/API mode)
    // ═══════════════════════════════════════════

    /// <summary>Base URL of the Phantom API when running in API-connected mode.</summary>
    public string? ApiBaseUrl { get; set; }

    /// <summary>API key for authenticating with the Phantom API.</summary>
    public string? ApiKey { get; set; }

    // ═══════════════════════════════════════════
    // Database
    // ═══════════════════════════════════════════

    /// <summary>Database provider: "Sqlite" or "Postgres".</summary>
    public string DatabaseProvider { get; set; } = "Sqlite";

    /// <summary>Database connection string.</summary>
    public string ConnectionString { get; set; } = "Data Source=phantom.db";

    // ═══════════════════════════════════════════
    // JWT Authentication
    // ═══════════════════════════════════════════

    /// <summary>Secret key for JWT signing (min 32 chars).</summary>
    public string JwtSecret { get; set; } = "SynzPhantom_B2B_JWT_Secret_Key_2026_ChangeInProduction!";

    /// <summary>JWT token expiration in hours.</summary>
    public int JwtExpirationHours { get; set; } = 24;

    /// <summary>JWT issuer claim.</summary>
    public string JwtIssuer { get; set; } = "SynzPhantom.API";

    /// <summary>JWT audience claim.</summary>
    public string JwtAudience { get; set; } = "SynzPhantom.Clients";
}
