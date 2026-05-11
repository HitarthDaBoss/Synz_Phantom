using Microsoft.EntityFrameworkCore;
using SynzPhantom.Core.Persistence.Entities;

namespace SynzPhantom.Core.Persistence.Repositories;

/// <summary>
/// Repository for alert rule management and alert history queries.
/// </summary>
public interface IAlertRepository
{
    // Rules
    Task<AlertRuleEntity> CreateRuleAsync(AlertRuleEntity rule);
    Task<AlertRuleEntity?> GetRuleByIdAsync(Guid id);
    Task<List<AlertRuleEntity>> GetEnabledRulesAsync();
    Task<List<AlertRuleEntity>> GetAllRulesAsync();
    Task<bool> UpdateRuleAsync(AlertRuleEntity rule);
    Task<bool> DeleteRuleAsync(Guid id);

    // History
    Task<AlertHistoryEntity> RecordDeliveryAsync(AlertHistoryEntity history);
    Task<(List<AlertHistoryEntity> Items, int TotalCount)> GetHistoryAsync(int page = 1, int pageSize = 50);
    Task<DateTime?> GetLastAlertTimeAsync(Guid ruleId);
}

public class AlertRepository : IAlertRepository
{
    private readonly PhantomDbContext _db;

    public AlertRepository(PhantomDbContext db) => _db = db;

    public async Task<AlertRuleEntity> CreateRuleAsync(AlertRuleEntity rule)
    {
        _db.AlertRules.Add(rule);
        await _db.SaveChangesAsync();
        return rule;
    }

    public async Task<AlertRuleEntity?> GetRuleByIdAsync(Guid id)
        => await _db.AlertRules.FirstOrDefaultAsync(r => r.Id == id);

    public async Task<List<AlertRuleEntity>> GetEnabledRulesAsync()
        => await _db.AlertRules.Where(r => r.IsEnabled).ToListAsync();

    public async Task<List<AlertRuleEntity>> GetAllRulesAsync()
        => await _db.AlertRules.OrderByDescending(r => r.CreatedAt).ToListAsync();

    public async Task<bool> UpdateRuleAsync(AlertRuleEntity rule)
    {
        _db.AlertRules.Update(rule);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteRuleAsync(Guid id)
    {
        var rule = await _db.AlertRules.FindAsync(id);
        if (rule == null) return false;
        _db.AlertRules.Remove(rule);
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<AlertHistoryEntity> RecordDeliveryAsync(AlertHistoryEntity history)
    {
        _db.AlertHistory.Add(history);
        await _db.SaveChangesAsync();
        return history;
    }

    public async Task<(List<AlertHistoryEntity> Items, int TotalCount)> GetHistoryAsync(int page, int pageSize)
    {
        var total = await _db.AlertHistory.CountAsync();
        var items = await _db.AlertHistory
            .OrderByDescending(h => h.SentAt)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Include(h => h.AlertRule)
            .ToListAsync();
        return (items, total);
    }

    public async Task<DateTime?> GetLastAlertTimeAsync(Guid ruleId)
    {
        return await _db.AlertHistory
            .Where(h => h.AlertRuleId == ruleId && h.Status == AlertDeliveryStatus.Sent)
            .OrderByDescending(h => h.SentAt)
            .Select(h => (DateTime?)h.SentAt)
            .FirstOrDefaultAsync();
    }
}
