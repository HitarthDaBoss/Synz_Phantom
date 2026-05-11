using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SynzPhantom.Core.Identity;

namespace SynzPhantom.Core.Persistence.Repositories;

/// <summary>
/// Repository for tenant, user, and API key management.
/// Handles authentication, authorization, and identity operations.
/// </summary>
public interface IIdentityRepository
{
    // Tenant operations
    Task<TenantEntity> CreateTenantAsync(string name, string slug, PlanTier plan = PlanTier.Free);
    Task<TenantEntity?> GetTenantByIdAsync(Guid id);
    Task<TenantEntity?> GetTenantBySlugAsync(string slug);

    // User operations
    Task<UserEntity> CreateUserAsync(Guid tenantId, string email, string displayName, string password, UserRole role);
    Task<UserEntity?> AuthenticateAsync(string email, string password);
    Task<UserEntity?> GetUserByIdAsync(Guid id);
    Task<List<UserEntity>> GetUsersAsync(Guid tenantId);
    Task<bool> UpdateUserRoleAsync(Guid userId, UserRole role);
    Task<bool> DeleteUserAsync(Guid userId);

    // API Key operations
    Task<(ApiKeyEntity Entity, string RawKey)> CreateApiKeyAsync(Guid tenantId, string label, string scopes);
    Task<ApiKeyEntity?> ValidateApiKeyAsync(string rawKey);
    Task<List<ApiKeyEntity>> GetApiKeysAsync(Guid tenantId);
    Task<bool> RevokeApiKeyAsync(Guid keyId);
}

public class IdentityRepository : IIdentityRepository
{
    private readonly PhantomDbContext _db;

    public IdentityRepository(PhantomDbContext db) => _db = db;

    // ═══════════════════════════════════════════
    // TENANT
    // ═══════════════════════════════════════════

    public async Task<TenantEntity> CreateTenantAsync(string name, string slug, PlanTier plan)
    {
        var tenant = new TenantEntity
        {
            Name = name,
            Slug = slug.ToLowerInvariant(),
            Plan = plan,
            MaxSensors = plan switch
            {
                PlanTier.Free => 3,
                PlanTier.Starter => 10,
                PlanTier.Professional => 50,
                PlanTier.Enterprise => 999,
                _ => 3,
            },
            MaxUsers = plan switch
            {
                PlanTier.Free => 5,
                PlanTier.Starter => 15,
                PlanTier.Professional => 50,
                PlanTier.Enterprise => 999,
                _ => 5,
            },
        };

        _db.Tenants.Add(tenant);
        await _db.SaveChangesAsync();
        return tenant;
    }

    public async Task<TenantEntity?> GetTenantByIdAsync(Guid id)
        => await _db.Tenants.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Id == id);

    public async Task<TenantEntity?> GetTenantBySlugAsync(string slug)
        => await _db.Tenants.IgnoreQueryFilters().FirstOrDefaultAsync(t => t.Slug == slug);

    // ═══════════════════════════════════════════
    // USER
    // ═══════════════════════════════════════════

    public async Task<UserEntity> CreateUserAsync(
        Guid tenantId, string email, string displayName, string password, UserRole role)
    {
        var user = new UserEntity
        {
            TenantId = tenantId,
            Email = email.ToLowerInvariant(),
            DisplayName = displayName,
            PasswordHash = BCrypt.Net.BCrypt.HashPassword(password),
            Role = role,
        };

        _db.Users.Add(user);
        await _db.SaveChangesAsync();
        return user;
    }

    public async Task<UserEntity?> AuthenticateAsync(string email, string password)
    {
        var user = await _db.Users.IgnoreQueryFilters()
            .Include(u => u.Tenant)
            .FirstOrDefaultAsync(u => u.Email == email.ToLowerInvariant() && u.IsActive);

        if (user == null) return null;
        if (!BCrypt.Net.BCrypt.Verify(password, user.PasswordHash)) return null;

        // Update last login
        user.LastLoginAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return user;
    }

    public async Task<UserEntity?> GetUserByIdAsync(Guid id)
        => await _db.Users.FirstOrDefaultAsync(u => u.Id == id);

    public async Task<List<UserEntity>> GetUsersAsync(Guid tenantId)
        => await _db.Users.Where(u => u.TenantId == tenantId)
            .OrderBy(u => u.DisplayName).ToListAsync();

    public async Task<bool> UpdateUserRoleAsync(Guid userId, UserRole role)
    {
        var user = await _db.Users.FindAsync(userId);
        if (user == null) return false;
        user.Role = role;
        await _db.SaveChangesAsync();
        return true;
    }

    public async Task<bool> DeleteUserAsync(Guid userId)
    {
        var user = await _db.Users.FindAsync(userId);
        if (user == null) return false;
        user.IsActive = false; // Soft delete
        await _db.SaveChangesAsync();
        return true;
    }

    // ═══════════════════════════════════════════
    // API KEY
    // ═══════════════════════════════════════════

    public async Task<(ApiKeyEntity Entity, string RawKey)> CreateApiKeyAsync(
        Guid tenantId, string label, string scopes)
    {
        // Generate a cryptographically secure random key
        var rawBytes = RandomNumberGenerator.GetBytes(32);
        var rawKey = $"sp_{Convert.ToBase64String(rawBytes).Replace("+", "").Replace("/", "").Replace("=", "")}";
        var keyHash = ComputeSha256(rawKey);

        var entity = new ApiKeyEntity
        {
            TenantId = tenantId,
            KeyHash = keyHash,
            KeyPrefix = rawKey[..12],
            Label = label,
            Scopes = scopes,
        };

        _db.ApiKeys.Add(entity);
        await _db.SaveChangesAsync();

        // Return the raw key — this is the ONLY time it's available in plaintext
        return (entity, rawKey);
    }

    public async Task<ApiKeyEntity?> ValidateApiKeyAsync(string rawKey)
    {
        var keyHash = ComputeSha256(rawKey);
        var entity = await _db.ApiKeys.IgnoreQueryFilters()
            .Include(k => k.Tenant)
            .FirstOrDefaultAsync(k => k.KeyHash == keyHash && !k.IsRevoked);

        if (entity == null) return null;
        if (entity.ExpiresAt.HasValue && entity.ExpiresAt < DateTime.UtcNow) return null;
        if (entity.Tenant?.IsActive != true) return null;

        // Update last used timestamp
        entity.LastUsedAt = DateTime.UtcNow;
        await _db.SaveChangesAsync();
        return entity;
    }

    public async Task<List<ApiKeyEntity>> GetApiKeysAsync(Guid tenantId)
        => await _db.ApiKeys.Where(k => k.TenantId == tenantId)
            .OrderByDescending(k => k.CreatedAt).ToListAsync();

    public async Task<bool> RevokeApiKeyAsync(Guid keyId)
    {
        var key = await _db.ApiKeys.FindAsync(keyId);
        if (key == null) return false;
        key.IsRevoked = true;
        await _db.SaveChangesAsync();
        return true;
    }

    private static string ComputeSha256(string input)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(input));
        return Convert.ToHexStringLower(bytes);
    }
}
