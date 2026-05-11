using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.IdentityModel.Tokens;
using SynzPhantom.Core.Config;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Persistence;
using SynzPhantom.Core.Persistence.Repositories;

namespace SynzPhantom.API.Middleware;

/// <summary>
/// Validates API key from X-API-Key header.
/// Sets tenant context for downstream use.
/// Falls through to JWT auth if no API key is present.
/// </summary>
public class ApiKeyAuthMiddleware
{
    private readonly RequestDelegate _next;

    public ApiKeyAuthMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, IIdentityRepository identityRepo, TenantContext tenantCtx)
    {
        // Skip auth for certain paths
        var path = context.Request.Path.Value?.ToLower() ?? "";
        if (path.Contains("/auth/login") || path.Contains("/auth/refresh") ||
            path.Contains("/health") || path.Contains("/swagger"))
        {
            await _next(context);
            return;
        }

        // Try API Key first
        if (context.Request.Headers.TryGetValue("X-API-Key", out var apiKeyValue))
        {
            var key = await identityRepo.ValidateApiKeyAsync(apiKeyValue.ToString());
            if (key != null)
            {
                tenantCtx.TenantId = key.TenantId;
                tenantCtx.ApiKeyId = key.Id;
                tenantCtx.IsAuthenticated = true;

                // Store scopes for authorization
                context.Items["ApiKeyScopes"] = key.GetScopes();
                context.Items["TenantId"] = key.TenantId;

                await _next(context);
                return;
            }

            context.Response.StatusCode = 401;
            await context.Response.WriteAsJsonAsync(new { error = "Invalid API key" });
            return;
        }

        // Try JWT Bearer token
        var authHeader = context.Request.Headers.Authorization.FirstOrDefault();
        if (authHeader?.StartsWith("Bearer ") == true)
        {
            var token = authHeader["Bearer ".Length..];
            var config = context.RequestServices.GetRequiredService<PhantomConfig>();

            try
            {
                var tokenHandler = new JwtSecurityTokenHandler();
                var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(config.JwtSecret));
                var validationParams = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidateAudience = true,
                    ValidateLifetime = true,
                    ValidateIssuerSigningKey = true,
                    ValidIssuer = config.JwtIssuer,
                    ValidAudience = config.JwtAudience,
                    IssuerSigningKey = key,
                };

                var principal = tokenHandler.ValidateToken(token, validationParams, out _);
                var tenantClaim = principal.FindFirst("tenant_id")?.Value;
                var userIdClaim = principal.FindFirst("user_id")?.Value;
                var roleClaim = principal.FindFirst(ClaimTypes.Role)?.Value;

                if (tenantClaim != null && userIdClaim != null)
                {
                    tenantCtx.TenantId = Guid.Parse(tenantClaim);
                    tenantCtx.UserId = Guid.Parse(userIdClaim);
                    tenantCtx.UserRole = Enum.Parse<UserRole>(roleClaim ?? "ReadOnly");
                    tenantCtx.IsAuthenticated = true;

                    context.Items["TenantId"] = tenantCtx.TenantId;
                    context.Items["UserRole"] = tenantCtx.UserRole;

                    await _next(context);
                    return;
                }
            }
            catch
            {
                // Token validation failed — fall through to 401
            }
        }

        context.Response.StatusCode = 401;
        await context.Response.WriteAsJsonAsync(new { error = "Authentication required. Provide X-API-Key header or Bearer token." });
    }
}

/// <summary>
/// Records every mutating request (POST/PUT/DELETE) to the audit log.
/// </summary>
public class AuditLogMiddleware
{
    private readonly RequestDelegate _next;

    public AuditLogMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, PhantomDbContext db, ITenantContext tenantCtx)
    {
        await _next(context);

        // Only audit mutating requests that succeeded
        if (context.Request.Method is not ("POST" or "PUT" or "DELETE")) return;
        if (context.Response.StatusCode >= 400) return;
        if (!tenantCtx.IsAuthenticated) return;

        var auditEntry = new AuditLogEntity
        {
            TenantId = tenantCtx.TenantId,
            ActorId = tenantCtx.UserId ?? tenantCtx.ApiKeyId,
            ActorType = tenantCtx.UserId.HasValue ? ActorType.User : ActorType.ApiKey,
            Action = $"{context.Request.Method} {context.Request.Path}",
            ResourceType = context.Request.Path.Value?.Split('/').LastOrDefault() ?? "unknown",
            Timestamp = DateTime.UtcNow,
            IpAddress = context.Connection.RemoteIpAddress?.ToString(),
        };

        db.AuditLog.Add(auditEntry);
        await db.SaveChangesAsync();
    }
}

