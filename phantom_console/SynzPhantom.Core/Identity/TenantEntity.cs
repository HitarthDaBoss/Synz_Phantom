namespace SynzPhantom.Core.Identity;

/// <summary>
/// B2B customer organization.
/// All data in the system is scoped to a tenant via global query filters.
/// </summary>
public class TenantEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();

    /// <summary>Display name — "Acme Corp".</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>URL-safe identifier — "acme-corp".</summary>
    public string Slug { get; set; } = string.Empty;

    /// <summary>Subscription tier — determines feature limits.</summary>
    public PlanTier Plan { get; set; } = PlanTier.Free;

    /// <summary>Max sensors allowed under this plan.</summary>
    public int MaxSensors { get; set; } = 3;

    /// <summary>Max user seats allowed under this plan.</summary>
    public int MaxUsers { get; set; } = 5;

    /// <summary>Whether the tenant account is active (can be suspended).</summary>
    public bool IsActive { get; set; } = true;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    /// <summary>Tenant-specific config overrides (JSON blob).</summary>
    public string? SettingsJson { get; set; }

    // Navigation properties
    public ICollection<UserEntity> Users { get; set; } = [];
    public ICollection<ApiKeyEntity> ApiKeys { get; set; } = [];
}

/// <summary>
/// Subscription plan tiers with increasing feature limits.
/// </summary>
public enum PlanTier
{
    Free,         // 3 sensors, 5 users, 1000 events/day
    Starter,      // 10 sensors, 15 users, 10k events/day
    Professional, // 50 sensors, 50 users, 100k events/day
    Enterprise,   // Unlimited
}
