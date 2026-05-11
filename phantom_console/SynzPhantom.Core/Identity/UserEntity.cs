namespace SynzPhantom.Core.Identity;

/// <summary>
/// Human user within a tenant organization.
/// Supports role-based access: Admin, Analyst, ReadOnly.
/// </summary>
public class UserEntity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid TenantId { get; set; }

    /// <summary>Login identifier (email address).</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Display name shown in the portal — "Jane Chen".</summary>
    public string DisplayName { get; set; } = string.Empty;

    /// <summary>BCrypt hashed password.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    /// <summary>Role determines endpoint access permissions.</summary>
    public UserRole Role { get; set; } = UserRole.ReadOnly;

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
    public DateTime? LastLoginAt { get; set; }
    public bool IsActive { get; set; } = true;

    // Navigation
    public TenantEntity? Tenant { get; set; }
}

/// <summary>
/// Role hierarchy: Admin > Analyst > ReadOnly.
/// Each role inherits all permissions of the roles below it.
/// </summary>
public enum UserRole
{
    /// <summary>View events and dashboard only.</summary>
    ReadOnly = 0,

    /// <summary>ReadOnly + acknowledge alerts, configure rules, export events.</summary>
    Analyst = 1,

    /// <summary>Analyst + manage users, sensors, API keys, billing.</summary>
    Admin = 2,
}
