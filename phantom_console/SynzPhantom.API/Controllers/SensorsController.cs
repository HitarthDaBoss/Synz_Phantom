using Microsoft.AspNetCore.Mvc;
using SynzPhantom.API.DTOs;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Persistence.Entities;
using SynzPhantom.Core.Persistence.Repositories;

namespace SynzPhantom.API.Controllers;

[ApiController]
[Route("api/v1/sensors")]
public class SensorsController : ControllerBase
{
    private readonly ISensorRepository _sensors;
    private readonly IIdentityRepository _identity;
    private readonly ITenantContext _ctx;

    public SensorsController(ISensorRepository sensors, IIdentityRepository identity, ITenantContext ctx)
    {
        _sensors = sensors;
        _identity = identity;
        _ctx = ctx;
    }

    [HttpGet]
    public async Task<IActionResult> List()
    {
        var sensors = await _sensors.GetAllAsync();
        return Ok(sensors.Select(SensorDto.From));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var sensor = await _sensors.GetByIdAsync(id);
        return sensor != null ? Ok(SensorDto.From(sensor)) : NotFound();
    }

    /// <summary>Register a new sensor. Returns sensor-specific API key.</summary>
    [HttpPost]
    public async Task<IActionResult> Register([FromBody] CreateSensorRequest request)
    {
        if (!IsAdmin()) return Forbid();

        var sensor = new SensorEntity
        {
            TenantId = _ctx.TenantId,
            Name = request.Name,
            Location = request.Location,
            ModelVersion = request.ModelVersion,
            SensorType = System.Enum.TryParse<SensorType>(request.SensorType, true, out var type) ? type : SensorType.SynzIntercept
        };

        await _sensors.CreateAsync(sensor);

        // Create a sensor-specific API key with telemetry scope
        var (_, rawKey) = await _identity.CreateApiKeyAsync(
            _ctx.TenantId, $"Sensor: {request.Name}", ApiScopes.SensorDefaults);

        return Ok(new SensorCreatedResponse(SensorDto.From(sensor), rawKey));
    }

    [HttpPut("{id}/heartbeat")]
    public async Task<IActionResult> Heartbeat(Guid id)
    {
        var ip = HttpContext.Connection.RemoteIpAddress?.ToString();
        var sensor = await _sensors.HeartbeatAsync(id, ip);
        return sensor != null ? Ok(SensorDto.From(sensor)) : NotFound();
    }

    [HttpDelete("{id}")]
    public async Task<IActionResult> Decommission(Guid id)
    {
        if (!IsAdmin()) return Forbid();
        var success = await _sensors.DecommissionAsync(id);
        return success ? Ok(new { message = "Sensor decommissioned" }) : NotFound();
    }

    private bool IsAdmin() =>
        (HttpContext.Items["UserRole"] is UserRole r && r >= UserRole.Admin) ||
        (HttpContext.Items["ApiKeyScopes"] is string[] s && s.Contains(ApiScopes.AdminFull));
}
