using Microsoft.EntityFrameworkCore;
using SynzPhantom.Core.Persistence.Entities;

namespace SynzPhantom.Core.Persistence.Repositories;

/// <summary>
/// Repository for sensor fleet management.
/// </summary>
public interface ISensorRepository
{
    Task<SensorEntity> CreateAsync(SensorEntity entity);
    Task<SensorEntity?> GetByIdAsync(Guid id);
    Task<List<SensorEntity>> GetAllAsync();
    Task<SensorEntity?> HeartbeatAsync(Guid sensorId, string? ipAddress);
    Task<bool> DecommissionAsync(Guid sensorId);
    Task UpdateStatusesAsync();
    Task IncrementCountersAsync(Guid sensorId, bool isThreat, bool isBlocked);
}

public class SensorRepository : ISensorRepository
{
    private readonly PhantomDbContext _db;

    public SensorRepository(PhantomDbContext db) => _db = db;

    public async Task<SensorEntity> CreateAsync(SensorEntity entity)
    {
        _db.Sensors.Add(entity);
        await _db.SaveChangesAsync();
        return entity;
    }

    public async Task<SensorEntity?> GetByIdAsync(Guid id)
        => await _db.Sensors.FirstOrDefaultAsync(s => s.Id == id);

    public async Task<List<SensorEntity>> GetAllAsync()
        => await _db.Sensors.OrderBy(s => s.Name).ToListAsync();

    public async Task<SensorEntity?> HeartbeatAsync(Guid sensorId, string? ipAddress)
    {
        var sensor = await _db.Sensors.FindAsync(sensorId);
        if (sensor == null) return null;

        sensor.LastHeartbeat = DateTime.UtcNow;
        sensor.Status = SensorStatus.Online;
        if (ipAddress != null) sensor.IpAddress = ipAddress;
        await _db.SaveChangesAsync();
        return sensor;
    }

    public async Task<bool> DecommissionAsync(Guid sensorId)
    {
        var sensor = await _db.Sensors.FindAsync(sensorId);
        if (sensor == null) return false;

        sensor.Status = SensorStatus.Decommissioned;
        await _db.SaveChangesAsync();
        return true;
    }

    /// <summary>
    /// Update sensor statuses based on heartbeat freshness.
    /// Called periodically by a background service.
    /// </summary>
    public async Task UpdateStatusesAsync()
    {
        var now = DateTime.UtcNow;
        var sensors = await _db.Sensors
            .Where(s => s.Status != SensorStatus.Decommissioned && s.Status != SensorStatus.Pending)
            .ToListAsync();

        foreach (var sensor in sensors)
        {
            if (sensor.LastHeartbeat == null) continue;

            var age = now - sensor.LastHeartbeat.Value;
            sensor.Status = age.TotalMinutes switch
            {
                <= 2 => SensorStatus.Online,
                <= 10 => SensorStatus.Stale,
                _ => SensorStatus.Offline,
            };
        }

        await _db.SaveChangesAsync();
    }

    public async Task IncrementCountersAsync(Guid sensorId, bool isThreat, bool isBlocked)
    {
        var sensor = await _db.Sensors.FindAsync(sensorId);
        if (sensor == null) return;

        sensor.TotalEventsProcessed++;
        if (isThreat) sensor.TotalThreatsDetected++;
        if (isBlocked) sensor.TotalBlocked++;
        await _db.SaveChangesAsync();
    }
}
