using Microsoft.AspNetCore.Mvc;
using SynzPhantom.API.DTOs;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Models;
using SynzPhantom.Core.Persistence.Repositories;

namespace SynzPhantom.API.Controllers;

[ApiController]
[Route("api/v1/events")]
public class EventsController : ControllerBase
{
    private readonly IThreatEventRepository _events;
    private readonly ITenantContext _ctx;

    public EventsController(IThreatEventRepository events, ITenantContext ctx)
    {
        _events = events;
        _ctx = ctx;
    }

    [HttpGet]
    public async Task<IActionResult> Query(
        [FromQuery] DateTime? from, [FromQuery] DateTime? to,
        [FromQuery] string? minLevel, [FromQuery] Guid? sensorId,
        [FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        ThreatLevel? level = minLevel != null ? Enum.Parse<ThreatLevel>(minLevel, true) : null;
        var (items, total) = await _events.QueryAsync(from, to, level, sensorId, page, pageSize);
        return Ok(new PagedResponse<EventDto>(items.Select(EventDto.From).ToList(), total, page, pageSize));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(Guid id)
    {
        var evt = await _events.GetByIdAsync(id);
        return evt != null ? Ok(EventDto.From(evt)) : NotFound();
    }

    [HttpPost("{id}/acknowledge")]
    public async Task<IActionResult> Acknowledge(Guid id, [FromBody] AcknowledgeRequest request)
    {
        if (!IsAnalyst()) return Forbid();
        var evt = await _events.AcknowledgeAsync(id, _ctx.UserId ?? Guid.Empty, request.Notes);
        return evt != null ? Ok(EventDto.From(evt)) : NotFound();
    }

    [HttpGet("stats")]
    public async Task<IActionResult> Stats([FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        var f = from ?? DateTime.UtcNow.AddDays(-1);
        var t = to ?? DateTime.UtcNow;
        var stats = await _events.GetStatsAsync(f, t);
        return Ok(new EventStatsDto(
            stats.TotalEvents, stats.TotalThreats, stats.TotalBlocked,
            stats.ByLevel.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
            stats.TopSlots, stats.AvgInferenceLatencyMs));
    }

    private bool IsAnalyst() =>
        HttpContext.Items["UserRole"] is UserRole r && r >= UserRole.Analyst;
}
