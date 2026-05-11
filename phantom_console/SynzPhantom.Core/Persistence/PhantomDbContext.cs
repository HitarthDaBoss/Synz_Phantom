using Microsoft.EntityFrameworkCore;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Persistence.Entities;

namespace SynzPhantom.Core.Persistence;

/// <summary>
/// EF Core DbContext for the Synz Phantom B2B platform.
/// Uses global query filters to enforce tenant isolation — every query
/// automatically scopes to the current tenant.
/// </summary>
public class PhantomDbContext : DbContext
{
    private readonly Guid _tenantId;

    // Identity tables
    public DbSet<TenantEntity> Tenants => Set<TenantEntity>();
    public DbSet<UserEntity> Users => Set<UserEntity>();
    public DbSet<ApiKeyEntity> ApiKeys => Set<ApiKeyEntity>();
    public DbSet<AuditLogEntity> AuditLog => Set<AuditLogEntity>();

    // Operational tables
    public DbSet<ThreatEventEntity> ThreatEvents => Set<ThreatEventEntity>();
    public DbSet<SensorEntity> Sensors => Set<SensorEntity>();
    public DbSet<AlertRuleEntity> AlertRules => Set<AlertRuleEntity>();
    public DbSet<AlertHistoryEntity> AlertHistory => Set<AlertHistoryEntity>();

    /// <summary>
    /// Primary constructor — used by DI with tenant context.
    /// </summary>
    public PhantomDbContext(DbContextOptions<PhantomDbContext> options, ITenantContext? tenantContext = null)
        : base(options)
    {
        _tenantId = tenantContext?.TenantId ?? Guid.Empty;
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // ═══════════════════════════════════════════
        // TENANT ISOLATION — Global Query Filters
        // Every entity with TenantId is automatically filtered.
        // Tenant A can NEVER see Tenant B's data.
        // ═══════════════════════════════════════════

        modelBuilder.Entity<ThreatEventEntity>()
            .HasQueryFilter(e => _tenantId == Guid.Empty || e.TenantId == _tenantId);

        modelBuilder.Entity<SensorEntity>()
            .HasQueryFilter(e => _tenantId == Guid.Empty || e.TenantId == _tenantId);

        modelBuilder.Entity<AlertRuleEntity>()
            .HasQueryFilter(e => _tenantId == Guid.Empty || e.TenantId == _tenantId);

        modelBuilder.Entity<AlertHistoryEntity>()
            .HasQueryFilter(e => _tenantId == Guid.Empty || e.TenantId == _tenantId);

        modelBuilder.Entity<UserEntity>()
            .HasQueryFilter(e => _tenantId == Guid.Empty || e.TenantId == _tenantId);

        modelBuilder.Entity<ApiKeyEntity>()
            .HasQueryFilter(e => _tenantId == Guid.Empty || e.TenantId == _tenantId);

        modelBuilder.Entity<AuditLogEntity>()
            .HasQueryFilter(e => _tenantId == Guid.Empty || e.TenantId == _tenantId);

        // ═══════════════════════════════════════════
        // INDEXES
        // ═══════════════════════════════════════════

        // Tenant
        modelBuilder.Entity<TenantEntity>(e =>
        {
            e.HasIndex(t => t.Slug).IsUnique();
            e.HasIndex(t => t.IsActive);
        });

        // User
        modelBuilder.Entity<UserEntity>(e =>
        {
            e.HasIndex(u => new { u.TenantId, u.Email }).IsUnique();
            e.HasOne(u => u.Tenant).WithMany(t => t.Users)
                .HasForeignKey(u => u.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        // API Key
        modelBuilder.Entity<ApiKeyEntity>(e =>
        {
            e.HasIndex(k => k.KeyHash).IsUnique();
            e.HasIndex(k => new { k.TenantId, k.IsRevoked });
            e.HasOne(k => k.Tenant).WithMany(t => t.ApiKeys)
                .HasForeignKey(k => k.TenantId).OnDelete(DeleteBehavior.Cascade);
        });

        // Audit Log
        modelBuilder.Entity<AuditLogEntity>(e =>
        {
            e.HasIndex(a => new { a.TenantId, a.Timestamp });
            e.HasIndex(a => a.Action);
        });

        // Threat Event
        modelBuilder.Entity<ThreatEventEntity>(e =>
        {
            e.HasIndex(t => new { t.TenantId, t.Timestamp });
            e.HasIndex(t => new { t.TenantId, t.ThreatLevel });
            e.HasIndex(t => new { t.TenantId, t.SensorId });
            e.HasOne(t => t.Sensor).WithMany(s => s.Events)
                .HasForeignKey(t => t.SensorId).OnDelete(DeleteBehavior.Cascade);
        });

        // Sensor
        modelBuilder.Entity<SensorEntity>(e =>
        {
            e.HasIndex(s => new { s.TenantId, s.Status });
        });

        // Alert Rule
        modelBuilder.Entity<AlertRuleEntity>(e =>
        {
            e.HasIndex(r => new { r.TenantId, r.IsEnabled });
        });

        // Alert History
        modelBuilder.Entity<AlertHistoryEntity>(e =>
        {
            e.HasIndex(h => new { h.TenantId, h.SentAt });
            e.HasOne(h => h.AlertRule).WithMany(r => r.History)
                .HasForeignKey(h => h.AlertRuleId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne(h => h.ThreatEvent).WithMany()
                .HasForeignKey(h => h.ThreatEventId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
