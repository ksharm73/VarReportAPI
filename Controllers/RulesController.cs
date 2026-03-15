using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using ReportApi.Models;
using ReportApi.RuleEngine;

namespace ReportApi.Controllers;

/// <summary>
/// Provides operations for inspecting and reloading business rules at runtime.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
[Produces("application/json")]
public class RulesController : ControllerBase
{
    private readonly IRuleLoader _ruleLoader;
    private readonly IMemoryCache _cache;
    private readonly ILogger<RulesController> _logger;

    public RulesController(
        IRuleLoader ruleLoader,
        IMemoryCache cache,
        ILogger<RulesController> logger)
    {
        _ruleLoader = ruleLoader;
        _cache      = cache;
        _logger     = logger;
    }

    /// <summary>
    /// Returns all active rules currently loaded.
    /// </summary>
    [HttpGet]
    [ProducesResponseType(typeof(RuleSet), StatusCodes.Status200OK)]
    public async Task<IActionResult> GetRules(CancellationToken ct)
    {
        var ruleSet = await _ruleLoader.LoadRulesAsync(ct);
        return Ok(ruleSet);
    }

    /// <summary>
    /// Forces a reload of the rules from the JSON file, clearing the cache.
    /// </summary>
    [HttpPost("reload")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ReloadRules(CancellationToken ct)
    {
        _cache.Remove("RuleEngine_Rules");
        _logger.LogInformation("Rules cache invalidated. Reloading rules.");

        var ruleSet = await _ruleLoader.LoadRulesAsync(ct);

        return Ok(new
        {
            message    = "Rules reloaded successfully.",
            totalRules = ruleSet.Rules.Count,
            activeRules = ruleSet.Rules.Count(r => r.IsActive)
        });
    }
}
