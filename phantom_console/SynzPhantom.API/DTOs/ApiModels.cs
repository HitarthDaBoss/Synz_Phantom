using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Models;
using SynzPhantom.Core.Persistence.Entities;

namespace SynzPhantom.API.DTOs;

// ═══════════════════════════════════════════
// AUTH
// ═══════════════════════════════════════════

public record LoginRequest(string Email, string Password);
public record LoginResponse(string Token, string RefreshToken, DateTime ExpiresAt, UserDto User);
public record RefreshRequest(string RefreshToken);

public record UserDto(Guid Id, string Email, string DisplayName, string Role)
{
    public static UserDto From(UserEntity u) =>
        new(u.Id, u.Email, u.DisplayName, u.Role.ToString());
}

public record CreateApiKeyRequest(string Label, string Scopes);
public record ApiKeyResponse(Guid Id, string KeyPrefix, string Label, string Scopes,
    DateTime CreatedAt, DateTime? ExpiresAt, DateTime? LastUsedAt, bool IsRevoked);

public record ApiKeyCreatedResponse(Guid Id, string KeyPrefix, string Label, string Scopes,
    string RawKey) // RawKey only shown ONCE at creation
{
    public static ApiKeyCreatedResponse From(ApiKeyEntity e, string rawKey) =>
        new(e.Id, e.KeyPrefix, e.Label, e.Scopes, rawKey);
}

// ═══════════════════════════════════════════
// TELEMETRY — Ingestion from Synz Intercept / Synz Phantom edge nodes
// ═══════════════════════════════════════════

/// <summary>
/// TelemetryRequest — Payload sent by edge nodes to report a detected event.
/// 
/// Fields:
///   SensorId         — The edge node's registered sensor GUID
///   Features         — Optional 384-dim feature vector (for server-side inference fallback)
///   AnomalyScore     — Pre-computed Wasserstein score from the edge ONNX model
///   SourceIp         — The attacker's IP address (from the eBPF packet parser)
///   DestPort         — Target port being attacked (e.g., 445 for SMB)
///   ActiveSlots      — Diagnostic slot labels (e.g., ["DoS", "SMB"])
///   IsBlocked        — Whether the kill switch fired on the edge node
///   InferenceLatencyUs — How long the edge ONNX inference took (microseconds)
/// </summary>
public record TelemetryRequest(
    Guid SensorId,
    float[]? Features = null,
    float? AnomalyScore = null,
    string? SourceIp = null,
    int DestPort = 0,
    string[]? ActiveSlots = null,
    bool IsBlocked = false,
    float? InferenceLatencyUs = null);

public record TelemetrySubmitRequest(Guid SensorId, float[] Features);
public record TelemetryBatchRequest(Guid SensorId, float[][] Features);

public record TelemetryResponse(
    Guid EventId, float AnomalyScore, string ThreatLevel,
    string[] ActiveSlots, bool IsBlocked, double InferenceLatencyMs);

// ═══════════════════════════════════════════
// EVENTS
// ═══════════════════════════════════════════

public record EventDto(
    Guid Id, DateTime Timestamp, string SourceIP, int DestPort,
    float AnomalyScore, string ThreatLevel, string[] ActiveSlots,
    bool IsBlocked, double InferenceLatencyMs,
    string? SensorName, Guid? AcknowledgedBy, string? Notes)
{
    public static EventDto From(ThreatEventEntity e)
    {
        var slots = System.Text.Json.JsonSerializer.Deserialize<string[]>(e.ActiveSlotsJson) ?? [];
        return new(e.Id, e.Timestamp, e.SourceIP, e.DestPort,
            e.AnomalyScore, e.ThreatLevel.ToString(), slots,
            e.IsBlocked, e.InferenceLatencyMs,
            e.Sensor?.Name, e.AcknowledgedBy, e.Notes);
    }
}

public record AcknowledgeRequest(string? Notes);

public record PagedResponse<T>(List<T> Items, int TotalCount, int Page, int PageSize);

public record EventStatsDto(
    long TotalEvents, long TotalThreats, long TotalBlocked,
    Dictionary<string, int> ByLevel, Dictionary<string, int> TopSlots,
    double AvgInferenceLatencyMs);

// ═══════════════════════════════════════════
// SENSORS
// ═══════════════════════════════════════════

public record CreateSensorRequest(string Name, string? Location, string? ModelVersion, string? SensorType = "SynzIntercept");

public record SensorDto(
    Guid Id, string Name, string? Location, string? ModelVersion,
    string Status, DateTime? LastHeartbeat, long TotalEvents,
    long TotalThreats, long TotalBlocked, string? IpAddress, string SensorType)
{
    public static SensorDto From(SensorEntity s) =>
        new(s.Id, s.Name, s.Location, s.ModelVersion,
            s.Status.ToString(), s.LastHeartbeat,
            s.TotalEventsProcessed, s.TotalThreatsDetected, s.TotalBlocked, s.IpAddress,
            s.SensorType.ToString());
}

public record SensorCreatedResponse(SensorDto Sensor, string ApiKey);

// ═══════════════════════════════════════════
// ALERTS
// ═══════════════════════════════════════════

public record CreateAlertRuleRequest(
    string Name, string Channel, string Endpoint,
    string MinThreatLevel, string? SlotFilter,
    int CooldownSeconds = 300, string? WebhookSecret = null);

public record AlertRuleDto(
    Guid Id, string Name, string Channel, string Endpoint,
    string MinThreatLevel, string? SlotFilter,
    bool IsEnabled, int CooldownSeconds)
{
    public static AlertRuleDto From(AlertRuleEntity r) =>
        new(r.Id, r.Name, r.Channel.ToString(), r.Endpoint,
            r.MinThreatLevel.ToString(), r.SlotFilter,
            r.IsEnabled, r.CooldownSeconds);
}

public record AlertHistoryDto(
    Guid Id, Guid AlertRuleId, string Channel,
    string Status, string? ErrorMessage, DateTime SentAt, double LatencyMs)
{
    public static AlertHistoryDto From(AlertHistoryEntity h) =>
        new(h.Id, h.AlertRuleId, h.Channel.ToString(),
            h.Status.ToString(), h.ErrorMessage, h.SentAt, h.DeliveryLatencyMs);
}

// ═══════════════════════════════════════════
// ADMIN
// ═══════════════════════════════════════════

public record CreateUserRequest(string Email, string DisplayName, string Password, string Role);
public record UpdateUserRoleRequest(string Role);
public record TenantInfoDto(Guid Id, string Name, string Slug, string Plan,
    int MaxSensors, int MaxUsers, int CurrentSensors, int CurrentUsers);

// ═══════════════════════════════════════════
// REPORTS
// ═══════════════════════════════════════════

public record ReportSummaryDto(
    DateTime From, DateTime To,
    long TotalEvents, long TotalThreats, long TotalBlocked,
    double BlockRate, Dictionary<string, int> ThreatsByLevel,
    Dictionary<string, int> TopAttackTypes, double AvgLatencyMs);
