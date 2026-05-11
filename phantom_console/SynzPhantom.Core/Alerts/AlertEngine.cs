using System.Text.Json;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Models;
using SynzPhantom.Core.Persistence.Entities;
using SynzPhantom.Core.Persistence.Repositories;

namespace SynzPhantom.Core.Alerts;

/// <summary>
/// Core alert processing engine.
/// Evaluates every AnomalyResult against tenant-configured rules,
/// handles deduplication, cooldown, escalation, and channel dispatch.
/// </summary>
public class AlertEngine
{
    private readonly IAlertRepository _alertRepo;
    private readonly Dictionary<string, IAlertChannel> _channels;

    // Dedup cache: key = "tenantId:sourceIP:topSlot", value = last fire time
    private readonly Dictionary<string, DateTime> _dedupCache = [];
    private static readonly TimeSpan DedupWindow = TimeSpan.FromMinutes(5);

    public AlertEngine(IAlertRepository alertRepo, IEnumerable<IAlertChannel> channels)
    {
        _alertRepo = alertRepo;
        _channels = channels.ToDictionary(c => c.ChannelType, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Evaluate a threat event against all enabled rules for the tenant.
    /// Dispatches alerts where rules match, respecting cooldown and dedup.
    /// </summary>
    public async Task EvaluateAsync(ThreatEventEntity threatEvent, string tenantName, string sensorName)
    {
        var activeSlots = JsonSerializer.Deserialize<string[]>(threatEvent.ActiveSlotsJson) ?? [];

        var rules = await _alertRepo.GetEnabledRulesAsync();

        foreach (var rule in rules)
        {
            // 1. Check threat level threshold
            if (threatEvent.ThreatLevel < rule.MinThreatLevel)
                continue;

            // 2. Check slot filter (if configured)
            if (!string.IsNullOrEmpty(rule.SlotFilter))
            {
                var requiredSlots = rule.SlotFilter.Split(',', StringSplitOptions.TrimEntries);
                if (!requiredSlots.Any(s => activeSlots.Contains(s, StringComparer.OrdinalIgnoreCase)))
                    continue;
            }

            // 3. Deduplication — suppress if same source IP + top slot fired recently
            var topSlot = activeSlots.FirstOrDefault() ?? "none";
            var dedupKey = $"{threatEvent.TenantId}:{threatEvent.SourceIP}:{topSlot}";
            if (_dedupCache.TryGetValue(dedupKey, out var lastFire) &&
                DateTime.UtcNow - lastFire < DedupWindow)
            {
                await RecordSuppressed(rule, threatEvent);
                continue;
            }

            // 4. Cooldown — check if this rule fired too recently
            var lastAlertTime = await _alertRepo.GetLastAlertTimeAsync(rule.Id);
            if (lastAlertTime.HasValue &&
                (DateTime.UtcNow - lastAlertTime.Value).TotalSeconds < rule.CooldownSeconds)
            {
                await RecordSuppressed(rule, threatEvent);
                continue;
            }

            // 5. Dispatch to the channel
            var payload = new AlertPayload
            {
                TenantId = threatEvent.TenantId,
                TenantName = tenantName,
                Event = threatEvent,
                SensorName = sensorName,
                ActiveSlots = activeSlots,
            };

            await DispatchAsync(rule, payload, threatEvent);
            _dedupCache[dedupKey] = DateTime.UtcNow;
        }

        // Cleanup old dedup entries
        CleanupDedupCache();
    }

    private async Task DispatchAsync(AlertRuleEntity rule, AlertPayload payload, ThreatEventEntity evt)
    {
        if (!_channels.TryGetValue(rule.Channel.ToString(), out var channel))
        {
            await RecordFailed(rule, evt, $"No handler for channel type: {rule.Channel}");
            return;
        }

        var result = await channel.SendAsync(payload, rule);

        var history = new AlertHistoryEntity
        {
            TenantId = evt.TenantId,
            AlertRuleId = rule.Id,
            ThreatEventId = evt.Id,
            Channel = rule.Channel,
            Status = result.Success ? AlertDeliveryStatus.Sent : AlertDeliveryStatus.Failed,
            ErrorMessage = result.ErrorMessage,
            DeliveryLatencyMs = result.LatencyMs,
        };

        await _alertRepo.RecordDeliveryAsync(history);
    }

    private async Task RecordSuppressed(AlertRuleEntity rule, ThreatEventEntity evt)
    {
        var history = new AlertHistoryEntity
        {
            TenantId = evt.TenantId,
            AlertRuleId = rule.Id,
            ThreatEventId = evt.Id,
            Channel = rule.Channel,
            Status = AlertDeliveryStatus.Suppressed,
            ErrorMessage = "Suppressed by cooldown/dedup",
        };
        await _alertRepo.RecordDeliveryAsync(history);
    }

    private async Task RecordFailed(AlertRuleEntity rule, ThreatEventEntity evt, string error)
    {
        var history = new AlertHistoryEntity
        {
            TenantId = evt.TenantId,
            AlertRuleId = rule.Id,
            ThreatEventId = evt.Id,
            Channel = rule.Channel,
            Status = AlertDeliveryStatus.Failed,
            ErrorMessage = error,
        };
        await _alertRepo.RecordDeliveryAsync(history);
    }

    private void CleanupDedupCache()
    {
        var expired = _dedupCache
            .Where(kv => DateTime.UtcNow - kv.Value > DedupWindow * 2)
            .Select(kv => kv.Key)
            .ToList();
        foreach (var key in expired)
            _dedupCache.Remove(key);
    }
}
