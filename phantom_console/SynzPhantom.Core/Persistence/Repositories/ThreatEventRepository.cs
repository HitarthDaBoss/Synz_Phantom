using Microsoft.EntityFrameworkCore;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Models;
using SynzPhantom.Core.Persistence.Entities;

namespace SynzPhantom.Core.Persistence.Repositories;

/// <summary>
/// Repository for threat event CRUD operations.
/// All queries are automatically scoped to the current tenant via global query filters.
/// </summary>
public interface IThreatEventRepository
{
    Task<ThreatEventEntity> CreateAsync(ThreatEventEntity entity);
    Task<ThreatEventEntity?> GetByIdAsync(Guid id);
    Task<(List<ThreatEventEntity> Items, int TotalCount)> QueryAsync(
        DateTime? from = null, DateTime? to = null,
        ThreatLevel? minLevel = null, Guid? sensorId = null,
        int page = 1, int pageSize = 50);
    Task<ThreatEventEntity?> AcknowledgeAsync(Guid eventId, Guid userId, string? notes);
    Task<EventStats> GetStatsAsync(DateTime from, DateTime to);
}

/// <summary>
/// Aggregate statistics for a time range.
/// </summary>
public record EventStats(
    long TotalEvents, long TotalThreats, long TotalBlocked,
    Dictionary<ThreatLevel, int> ByLevel,
    Dictionary<string, int> TopSlots,
    double AvgInferenceLatencyMs);

public class ThreatEventRepository : IThreatEventRepository
{
    private readonly PhantomDbContext _db;

    public ThreatEventRepository(PhantomDbContext db) => _db = db;

    public async Task<ThreatEventEntity> CreateAsync(ThreatEventEntity entity)
    {
        _db.ThreatEvents.Add(entity);
        await _db.SaveChangesAsync();
        return entity;
    }

    public async Task<ThreatEventEntity?> GetByIdAsync(Guid id)
        => await _db.ThreatEvents.Include(e => e.Sensor).FirstOrDefaultAsync(e => e.Id == id);

    public async Task<(List<ThreatEventEntity> Items, int TotalCount)> QueryAsync(
        DateTime? from, DateTime? to, ThreatLevel? minLevel, Guid? sensorId,
        int page, int pageSize)
    {
        var query = _db.ThreatEvents.AsQueryable();

        if (from.HasValue) query = query.Where(e => e.Timestamp >= from.Value);
        if (to.HasValue) query = query.Where(e => e.Timestamp <= to.Value);
        if (minLevel.HasValue) query = query.Where(e => e.ThreatLevel >= minLevel.Value);
        if (sensorId.HasValue) query = query.Where(e => e.SensorId == sensorId.Value);

        var total = await query.CountAsync();
        var items = await query
            .OrderByDescending(e => e.Timestamp)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Include(e => e.Sensor)
            .ToListAsync();

        return (items, total);
    }

    public async Task<ThreatEventEntity?> AcknowledgeAsync(Guid eventId, Guid userId, string? notes)
    {
        var entity = await _db.ThreatEvents.FindAsync(eventId);
        if (entity == null) return null;

        entity.AcknowledgedBy = userId;
        entity.AcknowledgedAt = DateTime.UtcNow;
        entity.Notes = notes;
        await _db.SaveChangesAsync();
        return entity;
    }

    public async Task<EventStats> GetStatsAsync(DateTime from, DateTime to)
    {
        var events = await _db.ThreatEvents
            .Where(e => e.Timestamp >= from && e.Timestamp <= to)
            .ToListAsync();

        var byLevel = events
            .GroupBy(e => e.ThreatLevel)
            .ToDictionary(g => g.Key, g => g.Count());

        // Parse active slots from JSON and count occurrences
        var topSlots = events
            .SelectMany(e => System.Text.Json.JsonSerializer
                .Deserialize<string[]>(e.ActiveSlotsJson) ?? [])
            .GroupBy(s => s)
            .OrderByDescending(g => g.Count())
            .Take(10)
            .ToDictionary(g => g.Key, g => g.Count());

        return new EventStats(
            TotalEvents: events.Count,
            TotalThreats: events.Count(e => e.ThreatLevel >= ThreatLevel.Medium),
            TotalBlocked: events.Count(e => e.IsBlocked),
            ByLevel: byLevel,
            TopSlots: topSlots,
            AvgInferenceLatencyMs: events.Count > 0 ? events.Average(e => e.InferenceLatencyMs) : 0);
    }
}
