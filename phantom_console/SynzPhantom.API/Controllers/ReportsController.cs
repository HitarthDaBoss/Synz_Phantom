using Microsoft.AspNetCore.Mvc;
using SynzPhantom.API.DTOs;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Persistence.Repositories;

namespace SynzPhantom.API.Controllers;

[ApiController]
[Route("api/v1/reports")]
public class ReportsController : ControllerBase
{
    private readonly IThreatEventRepository _events;

    public ReportsController(IThreatEventRepository events) => _events = events;

    [HttpGet("summary")]
    public async Task<IActionResult> Summary([FromQuery] DateTime? from, [FromQuery] DateTime? to)
    {
        var f = from ?? DateTime.UtcNow.AddDays(-7);
        var t = to ?? DateTime.UtcNow;
        var stats = await _events.GetStatsAsync(f, t);

        var blockRate = stats.TotalEvents > 0
            ? (double)stats.TotalBlocked / stats.TotalEvents : 0;

        return Ok(new ReportSummaryDto(
            f, t, stats.TotalEvents, stats.TotalThreats, stats.TotalBlocked,
            blockRate,
            stats.ByLevel.ToDictionary(kv => kv.Key.ToString(), kv => kv.Value),
            stats.TopSlots, stats.AvgInferenceLatencyMs));
    }
}
