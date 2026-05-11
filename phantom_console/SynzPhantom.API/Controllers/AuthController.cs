using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Mvc;
using Microsoft.IdentityModel.Tokens;
using SynzPhantom.API.DTOs;
using SynzPhantom.Core.Config;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Persistence.Repositories;

namespace SynzPhantom.API.Controllers;

[ApiController]
[Route("api/v1/auth")]
public class AuthController : ControllerBase
{
    private readonly IIdentityRepository _identity;
    private readonly PhantomConfig _config;

    public AuthController(IIdentityRepository identity, PhantomConfig config)
    {
        _identity = identity;
        _config = config;
    }

    /// <summary>Login with email + password. Returns JWT + refresh token.</summary>
    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var user = await _identity.AuthenticateAsync(request.Email, request.Password);
        if (user == null)
            return Unauthorized(new { error = "Invalid email or password" });

        if (user.Tenant?.IsActive != true)
            return Unauthorized(new { error = "Tenant account is suspended" });

        var (token, expiresAt) = GenerateJwt(user);
        var refreshToken = GenerateRefreshToken();

        return Ok(new LoginResponse(token, refreshToken, expiresAt, UserDto.From(user)));
    }

    /// <summary>List API keys for the current tenant (Admin only).</summary>
    [HttpGet("keys")]
    public async Task<IActionResult> ListApiKeys()
    {
        if (!IsAdmin()) return Forbid();

        var tenantId = GetTenantId();
        var keys = await _identity.GetApiKeysAsync(tenantId);

        return Ok(keys.Select(k => new ApiKeyResponse(
            k.Id, k.KeyPrefix, k.Label, k.Scopes,
            k.CreatedAt, k.ExpiresAt, k.LastUsedAt, k.IsRevoked)));
    }

    /// <summary>Create a new API key (Admin only). Raw key is shown ONCE.</summary>
    [HttpPost("keys")]
    public async Task<IActionResult> CreateApiKey([FromBody] CreateApiKeyRequest request)
    {
        if (!IsAdmin()) return Forbid();

        var tenantId = GetTenantId();
        var (entity, rawKey) = await _identity.CreateApiKeyAsync(tenantId, request.Label, request.Scopes);

        return Ok(ApiKeyCreatedResponse.From(entity, rawKey));
    }

    /// <summary>Revoke an API key (Admin only).</summary>
    [HttpDelete("keys/{id}")]
    public async Task<IActionResult> RevokeApiKey(Guid id)
    {
        if (!IsAdmin()) return Forbid();

        var success = await _identity.RevokeApiKeyAsync(id);
        return success ? Ok(new { message = "API key revoked" }) : NotFound();
    }

    private (string Token, DateTime ExpiresAt) GenerateJwt(UserEntity user)
    {
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_config.JwtSecret));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        var expiresAt = DateTime.UtcNow.AddHours(_config.JwtExpirationHours);

        var claims = new[]
        {
            new Claim("user_id", user.Id.ToString()),
            new Claim("tenant_id", user.TenantId.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.DisplayName),
            new Claim(ClaimTypes.Role, user.Role.ToString()),
        };

        var token = new JwtSecurityToken(
            issuer: _config.JwtIssuer,
            audience: _config.JwtAudience,
            claims: claims,
            expires: expiresAt,
            signingCredentials: credentials);

        return (new JwtSecurityTokenHandler().WriteToken(token), expiresAt);
    }

    private static string GenerateRefreshToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(64);
        return Convert.ToBase64String(bytes);
    }

    private Guid GetTenantId() =>
        HttpContext.Items["TenantId"] is Guid id ? id : Guid.Empty;

    private bool IsAdmin()
    {
        if (HttpContext.Items["UserRole"] is UserRole role)
            return role >= UserRole.Admin;
        if (HttpContext.Items["ApiKeyScopes"] is string[] scopes)
            return scopes.Contains(ApiScopes.AdminFull);
        return false;
    }
}
