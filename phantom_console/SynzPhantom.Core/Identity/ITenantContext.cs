namespace SynzPhantom.Core.Identity;

/// <summary>
/// Provides the current tenant context for scoped operations.
/// Set by middleware (API key or JWT auth) at the start of each request.
/// All repository queries automatically filter by this tenant.
/// </summary>
public interface ITenantContext
{
    /// <summary>Current tenant ID (set from auth middleware).</summary>
    Guid TenantId { get; }

    /// <summary>Current user ID if authenticated via JWT (null for API key auth).</summary>
    Guid? UserId { get; }

    /// <summary>Current user role (null for API key auth).</summary>
    UserRole? UserRole { get; }

    /// <summary>Current API key ID if authenticated via API key (null for JWT auth).</summary>
    Guid? ApiKeyId { get; }

    /// <summary>Whether the context has been set (auth succeeded).</summary>
    bool IsAuthenticated { get; }
}

/// <summary>
/// Mutable implementation of ITenantContext, set by auth middleware.
/// Registered as Scoped in DI so each request gets its own instance.
/// </summary>
public class TenantContext : ITenantContext
{
    public Guid TenantId { get; set; }
    public Guid? UserId { get; set; }
    public UserRole? UserRole { get; set; }
    public Guid? ApiKeyId { get; set; }
    public bool IsAuthenticated { get; set; }
}
