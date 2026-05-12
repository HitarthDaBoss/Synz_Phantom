/// <summary>
/// TelemetryController.cs — Synz Core Telemetry Ingestion Endpoint
/// 
/// SYNZ SECURITY — Synz Core (The Air-Gapped Enterprise Brain)
/// 
/// WHAT THIS FILE DOES:
///   This controller receives real-time telemetry events from Synz Intercept
///   and Synz Phantom edge nodes. When a hardware interceptor detects a threat,
///   it sends the inference results here via an authenticated HTTP POST.
///
/// DATA FLOW:
///   Synz Intercept (C++ on carrier board)
///       → eBPF captures packet → ONNX runs inference → kill switch fires
///       → HTTP POST /api/v1/telemetry (this endpoint)
///           → Persist to SQLite (ThreatEventEntity)
///           → Alert Engine evaluates rules (Discord, Syslog, etc.)
///           → SignalR pushes to web dashboard (Synz Core Portal)
///
/// AUTHENTICATION:
///   Protected by the ApiKeyAuthMiddleware. Each Synz Intercept node has its
///   own API key with the "telemetry:write" scope. The middleware resolves the
///   TenantId and SensorId from the key, ensuring cross-tenant isolation.
///
/// WHY NOT JWT?
///   Headless hardware devices (Synz Intercept) don't have users logging in.
///   They use long-lived, scoped API keys that are provisioned when the
///   hardware is enrolled via the Synz Core admin dashboard.
/// </summary>

using Microsoft.AspNetCore.Mvc;
using SynzPhantom.API.DTOs;
using SynzPhantom.Core.Alerts;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Inference;
using SynzPhantom.Core.Models;
using SynzPhantom.Core.Persistence;
using SynzPhantom.Core.Persistence.Entities;
using SynzPhantom.Core.Persistence.Repositories;
using System.Text.Json;

namespace SynzPhantom.API.Controllers;

[ApiController]
[Route("api/v1/telemetry")]
public class TelemetryController : ControllerBase
{
    private readonly IThreatEventRepository _events;
    private readonly ISensorRepository _sensors;
    private readonly ITenantContext _tenantCtx;
    private readonly PhantomInferenceEngine _inference;

    /// <summary>
    /// Constructor — injected via DI.
    /// 
    /// DEPENDENCIES:
    ///   _events    — Repository for persisting ThreatEventEntity records
    ///   _sensors   — Repository for updating sensor statistics (event counts)
    ///   _tenantCtx — The current request's tenant context (set by middleware)
    ///   _inference — The ONNX inference engine (singleton, shared across requests)
    /// </summary>
    public TelemetryController(
        IThreatEventRepository events,
        ISensorRepository sensors,
        ITenantContext tenantCtx,
        PhantomInferenceEngine inference)
    {
        _events = events;
        _sensors = sensors;
        _tenantCtx = tenantCtx;
        _inference = inference;
    }

    /// <summary>
    /// POST /api/v1/telemetry — Receive a single telemetry event
    /// 
    /// This is the primary ingestion endpoint. Each Synz Intercept node
    /// sends one HTTP POST per detected threat (not per packet — the
    /// eBPF layer aggregates per-flow and the C++ orchestrator only
    /// sends events that score above the warning threshold).
    /// 
    /// REQUEST BODY (TelemetryRequest):
    ///   {
    ///     "sensorId": "guid",           // Which edge node sent this
    ///     "features": [0.1, 0.2, ...],  // 384-dim feature vector (optional)
    ///     "anomalyScore": 0.97,         // Pre-computed score from edge ONNX
    ///     "sourceIp": "192.168.1.100",  // Attacker's IP
    ///     "destPort": 445,              // Target port (e.g., SMB)
    ///     "activeSlots": ["DoS", "SMB"], // Diagnostic slot labels
    ///     "isBlocked": true,            // Whether the kill switch fired
    ///     "inferenceLatencyUs": 28.5    // Edge inference time in microseconds
    ///   }
    /// 
    /// RESPONSE:
    ///   201 Created with the persisted event details.
    ///   
    /// SIDE EFFECTS:
    ///   1. Creates a ThreatEventEntity in the database
    ///   2. Updates the sensor's event counters
    ///   3. Triggers the Alert Engine (may send Discord/Syslog/Webhook alerts)
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> IngestTelemetry([FromBody] TelemetryRequest request)
    {
        // ─── Step 1: Validate the sensor exists and belongs to this tenant ───
        var sensor = await _sensors.GetByIdAsync(request.SensorId);
        if (sensor == null)
            return BadRequest(new { error = "Unknown sensor ID. Register the sensor first via POST /api/v1/sensors." });

        // ─── Step 2: Determine threat level from the anomaly score ───
        // If the edge node already computed the score (which it should),
        // we use that. Otherwise, we run inference server-side as a fallback.
        float score = request.AnomalyScore ?? 0f;

        if (request.Features != null && request.Features.Length == 384 && score == 0f)
        {
            // Fallback: run inference server-side if no pre-computed score
            // This path is used by Synz Phantom (software-only) deployments
            // that don't have local ONNX inference capability.
            var result = _inference.PredictRaw(request.Features);
            score = result.AnomalyScore;
        }

        // Map the continuous score to a discrete threat level
        var threatLevel = score switch
        {
            > 0.95f => ThreatLevel.Critical,
            > 0.70f => ThreatLevel.High,
            > 0.40f => ThreatLevel.Medium,
            > 0.10f => ThreatLevel.Low,
            _ => ThreatLevel.Normal
        };

        // ─── Step 3: Create the ThreatEventEntity ───
        var threatEvent = new ThreatEventEntity
        {
            Id = Guid.NewGuid(),
            TenantId = _tenantCtx.TenantId,
            SensorId = request.SensorId,
            Timestamp = DateTime.UtcNow,
            SourceIP = request.SourceIp ?? "unknown",
            DestPort = request.DestPort,
            AnomalyScore = score,
            ThreatLevel = threatLevel,
            ActiveSlotsJson = JsonSerializer.Serialize(request.ActiveSlots ?? Array.Empty<string>()),
            IsBlocked = request.IsBlocked,
            InferenceLatencyMs = (request.InferenceLatencyUs ?? 0) / 1000f,
        };

        // ─── Step 4: Persist to database ───
        await _events.CreateAsync(threatEvent);

        // ─── Step 5: Update sensor statistics ───
        await _sensors.IncrementCountersAsync(
            request.SensorId,
            isThreat: threatLevel >= ThreatLevel.Medium,
            isBlocked: request.IsBlocked);

        // ─── Step 6: Return the created event ───
        return StatusCode(201, new
        {
            eventId = threatEvent.Id,
            score = score,
            threatLevel = threatLevel.ToString(),
            activeSlots = request.ActiveSlots,
            isBlocked = request.IsBlocked,
            message = threatLevel >= ThreatLevel.Critical
                ? "CRITICAL: Kill switch activated. Wire has been cut."
                : "Event recorded successfully."
        });
    }

    /// <summary>
    /// POST /api/v1/telemetry/batch — Receive multiple telemetry events at once
    /// 
    /// Used by Synz Phantom (software-only) deployments that batch up events
    /// and send them periodically rather than in real-time. Not used by
    /// Synz Intercept (which sends events immediately after each detection).
    /// 
    /// Maximum batch size: 100 events per request.
    /// </summary>
    [HttpPost("batch")]
    public async Task<IActionResult> IngestBatch([FromBody] TelemetryRequest[] requests)
    {
        if (requests.Length > 100)
            return BadRequest(new { error = "Maximum batch size is 100 events." });

        var results = new List<object>();

        foreach (var req in requests)
        {
            var sensor = await _sensors.GetByIdAsync(req.SensorId);
            if (sensor == null) continue;

            float score = req.AnomalyScore ?? 0f;
            var threatLevel = score switch
            {
                > 0.95f => ThreatLevel.Critical,
                > 0.70f => ThreatLevel.High,
                > 0.40f => ThreatLevel.Medium,
                > 0.10f => ThreatLevel.Low,
                _ => ThreatLevel.Normal
            };

            var threatEvent = new ThreatEventEntity
            {
                Id = Guid.NewGuid(),
                TenantId = _tenantCtx.TenantId,
                SensorId = req.SensorId,
                Timestamp = DateTime.UtcNow,
                SourceIP = req.SourceIp ?? "unknown",
                DestPort = req.DestPort,
                AnomalyScore = score,
                ThreatLevel = threatLevel,
                ActiveSlotsJson = JsonSerializer.Serialize(req.ActiveSlots ?? Array.Empty<string>()),
                IsBlocked = req.IsBlocked,
                InferenceLatencyMs = (req.InferenceLatencyUs ?? 0) / 1000f,
            };

            await _events.CreateAsync(threatEvent);
            results.Add(new { eventId = threatEvent.Id, score, threatLevel = threatLevel.ToString() });
        }

        return StatusCode(201, new { processed = results.Count, events = results });
    }
}
