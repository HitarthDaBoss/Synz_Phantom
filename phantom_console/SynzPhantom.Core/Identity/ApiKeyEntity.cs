namespace SynzPhantom.Core.Identity;

/// <summary>
/// Machine-to-machine API key for sensors and integrations.
/// Supports multiple keys per tenant with fine-grained scope control.
/// </summary>
public class ApiKeyEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }

    /// <summary>SHA-256 hash of the actual key (never store plaintext).</summary>
    public string KeyHash { get; set; } = string.Empty;

    /// <summary>First 8 chars of the key for display — "sp_k8x2...".</summary>
    public string KeyPrefix { get; set; } = string.Empty;

    /// <summary>Human label — "Production Sensor #3".</summary>
    public string Label { get; set; } = string.Empty;

    /// <summary>
    /// Comma-separated scope list — "telemetry:write,events:read".
    /// Controls which API endpoints this key can access.
    /// </summary>
    public string Scopes { get; set; } = "telemetry:write,events:read";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? ExpiresAt { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public bool IsRevoked { get; set; }

    // Navigation
    public TenantEntity? Tenant { get; set; }

    /// <summary>Check if this key grants the given scope.</summary>
    public bool HasScope(string scope) =>
        !IsRevoked && (ExpiresAt == null || ExpiresAt > DateTime.UtcNow) &&
        GetScopes().Contains(scope, StringComparer.OrdinalIgnoreCase);

    /// <summary>Parse scope string into individual scopes.</summary>
    public string[] GetScopes() =>
        Scopes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>
/// Well-known API key scopes for fine-grained access control.
/// </summary>
public static class ApiScopes
{
    public const string TelemetryWrite = "telemetry:write";
    public const string EventsRead = "events:read";
    public const string EventsWrite = "events:write";
    public const string SensorsRead = "sensors:read";
    public const string SensorsWrite = "sensors:write";
    public const string SensorHeartbeat = "sensor:heartbeat";
    public const string AlertsRead = "alerts:read";
    public const string AlertsWrite = "alerts:write";
    public const string AdminFull = "admin:full";

    public static readonly string[] AllScopes =
    [
        TelemetryWrite, EventsRead, EventsWrite,
        SensorsRead, SensorsWrite, SensorHeartbeat,
        AlertsRead, AlertsWrite, AdminFull,
    ];

    /// <summary>Default scopes for a sensor API key.</summary>
    public static string SensorDefaults => $"{TelemetryWrite},{EventsRead},{SensorHeartbeat}";

    /// <summary>Full access scopes for admin API key.</summary>
    public static string AdminDefaults => string.Join(",", AllScopes);
}
