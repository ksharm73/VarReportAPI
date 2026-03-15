using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using ReportApi.Models;

namespace ReportApi.RuleEngine;

// ════════════════════════════════════════════════════════════════════
//  INTERFACES
// ════════════════════════════════════════════════════════════════════

/// <summary>
/// Generic rule engine.  Apply all active rules from the JSON config to a single record.
/// TRecord = the record type (VaRRow).
/// TContext = the read-only snapshot passed to every condition function (RuleContext).
/// </summary>
public interface IRuleEngine<TRecord, TContext>
{
    Task<RuleEngineResult> ApplyRulesAsync(
        TRecord  record,
        TContext context,
        CancellationToken ct = default);
}

/// <summary>Loads and (optionally) caches the rule definitions from rules.json.</summary>
public interface IRuleLoader
{
    Task<RuleSet> LoadRulesAsync(CancellationToken ct = default);
}

// ════════════════════════════════════════════════════════════════════
//  RULE LOADER  (reads rules.json, caches in IMemoryCache)
// ════════════════════════════════════════════════════════════════════

public class JsonRuleLoader : IRuleLoader
{
    private const string CacheKey = "RuleEngine_Rules";

    private readonly string _rulesFilePath;
    private readonly bool   _enableCaching;
    private readonly int    _cacheDurationMinutes;
    private readonly IMemoryCache _cache;
    private readonly ILogger<JsonRuleLoader> _logger;

    public JsonRuleLoader(IConfiguration config, IMemoryCache cache, ILogger<JsonRuleLoader> logger)
    {
        _rulesFilePath        = config["RuleEngine:RulesFilePath"] ?? "rules.json";
        _enableCaching        = bool.Parse(config["RuleEngine:EnableCaching"] ?? "true");
        _cacheDurationMinutes = int.Parse(config["RuleEngine:CacheDurationMinutes"] ?? "60");
        _cache  = cache;
        _logger = logger;
    }

    public async Task<RuleSet> LoadRulesAsync(CancellationToken ct = default)
    {
        if (_enableCaching && _cache.TryGetValue(CacheKey, out RuleSet? cached) && cached is not null)
        {
            _logger.LogDebug("Rules loaded from cache.");
            return cached;
        }

        if (!File.Exists(_rulesFilePath))
            throw new FileNotFoundException($"Rules file not found: {_rulesFilePath}");

        var json    = await File.ReadAllTextAsync(_rulesFilePath, ct);
        var ruleSet = JsonSerializer.Deserialize<RuleSet>(json,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Failed to deserialise rules.json.");

        if (_enableCaching)
        {
            _cache.Set(CacheKey, ruleSet, TimeSpan.FromMinutes(_cacheDurationMinutes));
            _logger.LogInformation("Rules cached for {M} minutes.", _cacheDurationMinutes);
        }

        _logger.LogInformation("Loaded {N} rules from {Path}.", ruleSet.Rules.Count, _rulesFilePath);
        return ruleSet;
    }
}

// ════════════════════════════════════════════════════════════════════
//  CONDITION REGISTRY
//  Each entry is a plain C# function:  (VaRRow, RuleContext) → bool
//  The JSON rule references the function by name via "conditionFn".
// ════════════════════════════════════════════════════════════════════

public interface IConditionRegistry<TRecord, TContext>
{
    /// <summary>Returns true when the named condition function evaluates to true.</summary>
    bool Evaluate(string conditionFn, TRecord record, TContext context);
}

public class VaRConditionRegistry : IConditionRegistry<VaRRow, RuleContext>
{
    private readonly ILogger<VaRConditionRegistry> _logger;

    // ── Condition catalogue ──────────────────────────────────────────
    // Add new conditions here — no changes required anywhere else.
    private readonly Dictionary<string, Func<VaRRow, RuleContext, bool>> _conditions;

    public VaRConditionRegistry(ILogger<VaRConditionRegistry> logger)
    {
        _logger = logger;

        _conditions = new(StringComparer.OrdinalIgnoreCase)
        {
            // ── Net vs VaR Limit ─────────────────────────────────────
            ["IsLimitBreached"] = (row, _) =>
                row.Net.HasValue && row.VaRLimit.HasValue && row.Net.Value > row.VaRLimit.Value,

            // ── Sign checks ──────────────────────────────────────────
            ["IsNetNegative"] = (row, _) =>
                row.Net.HasValue && row.Net.Value < 0m,

            ["IsNetPositive"] = (row, _) =>
                row.Net.HasValue && row.Net.Value > 0m,

            // ── Magnitude checks ─────────────────────────────────────
            ["IsNetAbove5M"] = (row, _) =>
                row.Net.HasValue && row.Net.Value > 5_000_000m,

            ["IsNetAbove1M"] = (row, _) =>
                row.Net.HasValue && row.Net.Value > 1_000_000m,

            // ── Null / missing data ──────────────────────────────────
            ["HasNoNet"] = (row, _) =>
                !row.Net.HasValue,

            ["HasNoVaRLimit"] = (row, _) =>
                !row.VaRLimit.HasValue,

            ["IsLeafNode"] = (row, _) =>
                !row.IsSummary,

            ["IsSummaryNode"] = (row, _) =>
                row.IsSummary,

            // ── Cross-record context example ─────────────────────────
            // True when this row's Net is the largest positive Net in the report.
            ["IsMaxNetInReport"] = (row, ctx) =>
                row.Net.HasValue
                && row.Net == ctx.AllRows
                    .Where(r => r.Net.HasValue)
                    .Max(r => r.Net),
        };
    }

    public bool Evaluate(string conditionFn, VaRRow row, RuleContext ctx)
    {
        if (!_conditions.TryGetValue(conditionFn, out var fn))
        {
            _logger.LogWarning("Condition function '{Fn}' is not registered.", conditionFn);
            return false;
        }

        try   { return fn(row, ctx); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error in condition '{Fn}'.", conditionFn);
            return false;
        }
    }
}

// ════════════════════════════════════════════════════════════════════
//  ACTION REGISTRY
//  Each entry is a plain C# method:  (VaRRow, Dictionary<string,string>) → void
//  The JSON rule references the method by name via "actionFn".
// ════════════════════════════════════════════════════════════════════

public interface IActionRegistry<TRecord>
{
    void Execute(string actionFn, TRecord record, Dictionary<string, string> parameters);
}

public class VaRActionRegistry : IActionRegistry<VaRRow>
{
    private readonly ILogger<VaRActionRegistry> _logger;

    // ── Action catalogue ─────────────────────────────────────────────
    // Add new actions here — no changes required anywhere else.
    private readonly Dictionary<string, Action<VaRRow, Dictionary<string, string>>> _actions;

    public VaRActionRegistry(ILogger<VaRActionRegistry> logger)
    {
        _logger = logger;

        _actions = new(StringComparer.OrdinalIgnoreCase)
        {
            // Marks Net > VaRLimit
            ["SetLimitBreached"] = (row, p) =>
            {
                row.IsLimitBreached = true;
                SetSeverity(row, p);
                AddMessage(row, p);
            },

            // Marks negative Net
            ["SetNegativeNet"] = (row, p) =>
            {
                row.HasNegativeNet = true;
                SetSeverity(row, p);
                AddMessage(row, p);
            },

            // Generic severity escalation (does NOT downgrade existing severity)
            ["EscalateSeverity"] = (row, p) =>
            {
                SetSeverity(row, p);
                AddMessage(row, p);
            },

            // Appends an informational message without touching severity
            ["AddInfo"] = (row, p) =>
                AddMessage(row, p),

            // Marks the row as a summary node (in case not set from DB)
            ["MarkSummary"] = (row, p) =>
            {
                row.IsSummary = true;
                AddMessage(row, p);
            },
        };
    }

    public void Execute(string actionFn, VaRRow row, Dictionary<string, string> parameters)
    {
        if (!_actions.TryGetValue(actionFn, out var action))
        {
            _logger.LogWarning("Action function '{Fn}' is not registered.", actionFn);
            return;
        }

        try   { action(row, parameters); }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error executing action '{Fn}'.", actionFn);
        }
    }

    // ── Shared helpers ───────────────────────────────────────────────

    private static readonly Dictionary<string, int> SeverityRank =
        new(StringComparer.OrdinalIgnoreCase)
        { ["LOW"] = 1, ["MEDIUM"] = 2, ["HIGH"] = 3 };

    /// <summary>
    /// Sets severity only if the new level is higher than the current one,
    /// so a HIGH from one rule is never downgraded to MEDIUM by a later rule.
    /// </summary>
    private static void SetSeverity(VaRRow row, Dictionary<string, string> p)
    {
        if (!p.TryGetValue("severity", out var newSev) || string.IsNullOrEmpty(newSev))
            return;

        var currentRank = row.Severity is not null && SeverityRank.TryGetValue(row.Severity, out var r) ? r : 0;
        var newRank     = SeverityRank.TryGetValue(newSev, out var nr) ? nr : 0;

        if (newRank > currentRank)
            row.Severity = newSev.ToUpperInvariant();
    }

    private static void AddMessage(VaRRow row, Dictionary<string, string> p)
    {
        if (p.TryGetValue("message", out var msg) && !string.IsNullOrEmpty(msg))
            row.RuleMessages.Add(msg);
    }
}

// ════════════════════════════════════════════════════════════════════
//  RULE ENGINE  (orchestrates loader + registry)
// ════════════════════════════════════════════════════════════════════

public class VaRRuleEngine : IRuleEngine<VaRRow, RuleContext>
{
    private readonly IRuleLoader _loader;
    private readonly IConditionRegistry<VaRRow, RuleContext> _conditions;
    private readonly IActionRegistry<VaRRow> _actions;
    private readonly ILogger<VaRRuleEngine> _logger;

    public VaRRuleEngine(
        IRuleLoader loader,
        IConditionRegistry<VaRRow, RuleContext> conditions,
        IActionRegistry<VaRRow> actions,
        ILogger<VaRRuleEngine> logger)
    {
        _loader     = loader;
        _conditions = conditions;
        _actions    = actions;
        _logger     = logger;
    }

    public async Task<RuleEngineResult> ApplyRulesAsync(
        VaRRow row, RuleContext ctx, CancellationToken ct = default)
    {
        var ruleSet = await _loader.LoadRulesAsync(ct);

        var active = ruleSet.Rules
            .Where(r => r.IsActive)
            .OrderBy(r => r.Priority)
            .ToList();

        var result = new RuleEngineResult { TotalRulesEvaluated = active.Count };

        foreach (var rule in active)
        {
            // 1. Evaluate the condition function — returns true/false
            bool conditionMet = _conditions.Evaluate(rule.ConditionFn, row, ctx);

            _logger.LogDebug(
                "Rule '{Name}': condition '{Fn}' → {Result}",
                rule.Name, rule.ConditionFn, conditionMet);

            if (!conditionMet) continue;

            // 2. Condition is true → execute the action function
            _logger.LogInformation(
                "Rule '{Name}' fired on '{Hierarchy}' → action '{ActionFn}'.",
                rule.Name, row.Hierarchy, rule.ActionFn);

            _actions.Execute(rule.ActionFn, row, rule.ActionParameters);

            result.FiredRuleNames.Add(rule.Name);
            result.RulesFired++;
        }

        return result;
    }
}
