using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using SynzPhantom.API.DTOs;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Persistence;
using SynzPhantom.Core.Persistence.Repositories;

namespace SynzPhantom.API.Controllers;

[ApiController]
[Route("api/v1/admin")]
public class AdminController : ControllerBase
{
    private readonly IIdentityRepository _identity;
    private readonly PhantomDbContext _db;
    private readonly ITenantContext _ctx;

    public AdminController(IIdentityRepository identity, PhantomDbContext db, ITenantContext ctx)
    {
        _identity = identity;
        _db = db;
        _ctx = ctx;
    }

    [HttpGet("users")]
    public async Task<IActionResult> ListUsers()
    {
        if (!IsAdmin()) return Forbid();
        var users = await _identity.GetUsersAsync(_ctx.TenantId);
        return Ok(users.Select(UserDto.From));
    }

    [HttpPost("users")]
    public async Task<IActionResult> CreateUser([FromBody] CreateUserRequest request)
    {
        if (!IsAdmin()) return Forbid();
        var role = Enum.Parse<UserRole>(request.Role, true);
        var user = await _identity.CreateUserAsync(_ctx.TenantId, request.Email, request.DisplayName, request.Password, role);
        return Ok(UserDto.From(user));
    }

    [HttpPut("users/{id}/role")]
    public async Task<IActionResult> UpdateRole(Guid id, [FromBody] UpdateUserRoleRequest request)
    {
        if (!IsAdmin()) return Forbid();
        var role = Enum.Parse<UserRole>(request.Role, true);
        var success = await _identity.UpdateUserRoleAsync(id, role);
        return success ? Ok(new { message = "Role updated" }) : NotFound();
    }

    [HttpDelete("users/{id}")]
    public async Task<IActionResult> DeleteUser(Guid id)
    {
        if (!IsAdmin()) return Forbid();
        var success = await _identity.DeleteUserAsync(id);
        return success ? Ok(new { message = "User deactivated" }) : NotFound();
    }

    [HttpGet("plan")]
    public async Task<IActionResult> GetPlan()
    {
        if (!IsAdmin()) return Forbid();
        var tenant = await _identity.GetTenantByIdAsync(_ctx.TenantId);
        if (tenant == null) return NotFound();

        var sensorCount = await _db.Sensors.CountAsync();
        var userCount = await _db.Users.CountAsync();

        return Ok(new TenantInfoDto(
            tenant.Id, tenant.Name, tenant.Slug, tenant.Plan.ToString(),
            tenant.MaxSensors, tenant.MaxUsers, sensorCount, userCount));
    }

    [HttpGet("audit-log")]
    public async Task<IActionResult> AuditLog([FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        if (!IsAdmin()) return Forbid();
        var total = await _db.AuditLog.CountAsync();
        var items = await _db.AuditLog
            .OrderByDescending(a => a.Timestamp)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .ToListAsync();

        return Ok(new { items, totalCount = total, page, pageSize });
    }

    private bool IsAdmin() =>
        (HttpContext.Items["UserRole"] is UserRole r && r >= UserRole.Admin) ||
        (HttpContext.Items["ApiKeyScopes"] is string[] s && s.Contains(ApiScopes.AdminFull));
}
