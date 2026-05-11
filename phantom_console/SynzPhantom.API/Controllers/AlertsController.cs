using Microsoft.AspNetCore.Mvc;
using SynzPhantom.API.DTOs;
using SynzPhantom.Core.Identity;
using SynzPhantom.Core.Models;
using SynzPhantom.Core.Persistence.Entities;
using SynzPhantom.Core.Persistence.Repositories;

namespace SynzPhantom.API.Controllers;

[ApiController]
[Route("api/v1/alerts")]
public class AlertsController : ControllerBase
{
    private readonly IAlertRepository _alerts;
    private readonly ITenantContext _ctx;

    public AlertsController(IAlertRepository alerts, ITenantContext ctx)
    {
        _alerts = alerts;
        _ctx = ctx;
    }

    [HttpGet("rules")]
    public async Task<IActionResult> ListRules()
    {
        var rules = await _alerts.GetAllRulesAsync();
        return Ok(rules.Select(AlertRuleDto.From));
    }

    [HttpPost("rules")]
    public async Task<IActionResult> CreateRule([FromBody] CreateAlertRuleRequest request)
    {
        if (!IsAnalyst()) return Forbid();

        var rule = new AlertRuleEntity
        {
            TenantId = _ctx.TenantId,
            Name = request.Name,
            Channel = Enum.Parse<AlertChannelType>(request.Channel, true),
            Endpoint = request.Endpoint,
            MinThreatLevel = Enum.Parse<ThreatLevel>(request.MinThreatLevel, true),
            SlotFilter = request.SlotFilter,
            CooldownSeconds = request.CooldownSeconds,
            WebhookSecret = request.WebhookSecret,
        };

        await _alerts.CreateRuleAsync(rule);
        return Ok(AlertRuleDto.From(rule));
    }

    [HttpPut("rules/{id}")]
    public async Task<IActionResult> UpdateRule(Guid id, [FromBody] CreateAlertRuleRequest request)
    {
        if (!IsAnalyst()) return Forbid();

        var rule = await _alerts.GetRuleByIdAsync(id);
        if (rule == null) return NotFound();

        rule.Name = request.Name;
        rule.Channel = Enum.Parse<AlertChannelType>(request.Channel, true);
        rule.Endpoint = request.Endpoint;
        rule.MinThreatLevel = Enum.Parse<ThreatLevel>(request.MinThreatLevel, true);
        rule.SlotFilter = request.SlotFilter;
        rule.CooldownSeconds = request.CooldownSeconds;
        rule.WebhookSecret = request.WebhookSecret;

        await _alerts.UpdateRuleAsync(rule);
        return Ok(AlertRuleDto.From(rule));
    }

    [HttpDelete("rules/{id}")]
    public async Task<IActionResult> DeleteRule(Guid id)
    {
        if (!IsAnalyst()) return Forbid();
        var success = await _alerts.DeleteRuleAsync(id);
        return success ? Ok(new { message = "Rule deleted" }) : NotFound();
    }

    [HttpGet("history")]
    public async Task<IActionResult> History([FromQuery] int page = 1, [FromQuery] int pageSize = 50)
    {
        var (items, total) = await _alerts.GetHistoryAsync(page, pageSize);
        return Ok(new PagedResponse<AlertHistoryDto>(
            items.Select(AlertHistoryDto.From).ToList(), total, page, pageSize));
    }

    private bool IsAnalyst() =>
        (HttpContext.Items["UserRole"] is UserRole r && r >= UserRole.Analyst) ||
        (HttpContext.Items["ApiKeyScopes"] is string[] s && s.Contains(ApiScopes.AlertsWrite));
}
