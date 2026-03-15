namespace ReportApi.Models;

// ═══════════════════════════════════════════════════════════════════
//  REQUEST
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// Accepted by both GET (query-string) and POST (JSON body).
/// reportDate  → SystemDate in etl.TRCP1_DataDictionary
/// revalType   → RevalType  in etl.TRCP1_DataDictionary (e.g. "EOD")
/// </summary>
public record VaRReportRequest
{
    public DateTime ReportDate { get; init; }
    public string   RevalType  { get; init; } = string.Empty;
}

// ═══════════════════════════════════════════════════════════════════
//  RAW ROW FROM etl.TRCP1_DataDictionary
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// One row from the source table, exactly as Dapper maps it.
/// Example DataKey values:
///   DPG_VAR_Net_HK Trading_HK
///   DPG_VAR_Net_LN Trading_LN
///   DPG_VAR_Net_Net                  ← overall net
///   DPG_VAR_VaR*_HK Trading_HK
///   DPG_VAR_VaR*_Net
/// </summary>
public class DataDictionaryRow
{
    public DateTime SystemDate { get; set; }
    public string   Site       { get; set; } = string.Empty;
    public string   RevalType  { get; set; } = string.Empty;
    public string   DataKey    { get; set; } = string.Empty;
    public decimal? Value      { get; set; }       // numeric value  (Net column)
    public string?  ValueTxt   { get; set; }       // text label     (e.g. "HK", "LN")
    public DateTime RunTime    { get; set; }
}

// ═══════════════════════════════════════════════════════════════════
//  PARSED / ENRICHED OUTPUT ROW  (one entry per hierarchy node)
// ═══════════════════════════════════════════════════════════════════

/// <summary>
/// The flat key-value row the UI table renders.
/// null  →  displayed as "None" by the UI.
/// </summary>
public class VaRRow
{
    // ── Core columns from the spreadsheet ───────────────────────────
    /// <summary>Display name in the Hierarchy column (e.g. "HK Trading (HK)").</summary>
    public string   Hierarchy { get; set; } = string.Empty;

    /// <summary>Net value from DPG_VAR_Net_* DataKey. Null = "None".</summary>
    public decimal? Net       { get; set; }

    /// <summary>VaR limit from DPG_VAR_VaR*_* DataKey. Null = "None".</summary>
    public decimal? VaRLimit  { get; set; }

    // ── Structural metadata (used for UI indentation / tree build) ───
    /// <summary>
    /// Depth in the hierarchy (0 = root "VaR", 1 = group, 2 = sub-group / leaf).
    /// Derived from the DataKey suffix.
    /// </summary>
    public int  Depth     { get; set; }

    /// <summary>True for parent/rollup nodes that carry no Net of their own.</summary>
    public bool IsSummary { get; set; }

    // ── Rule-engine annotations (populated at runtime) ───────────────
    public bool?  IsLimitBreached { get; set; }
    public bool?  HasNegativeNet  { get; set; }

    /// <summary>"HIGH" | "MEDIUM" | "LOW" — set by rule actions.</summary>
    public string? Severity { get; set; }

    /// <summary>Human-readable messages from every fired rule.</summary>
    public List<string> RuleMessages { get; set; } = [];
}

// ═══════════════════════════════════════════════════════════════════
//  API RESPONSE
// ═══════════════════════════════════════════════════════════════════

public record VaRReportResponse
{
    public bool     Success      { get; init; }
    public string   Message      { get; init; } = string.Empty;
    public DateTime ReportDate   { get; init; }
    public string   RevalType    { get; init; } = string.Empty;
    public int      TotalRows    { get; init; }
    public int      RulesApplied { get; init; }

    /// <summary>
    /// Flat list — row order matches the spreadsheet top-to-bottom.
    /// Each object is a pure key-value bag: { hierarchy, net, vaRLimit, … }.
    /// </summary>
    public IReadOnlyList<VaRRow> Rows { get; init; } = [];

    public DateTime GeneratedAt { get; init; } = DateTime.UtcNow;
}

// ═══════════════════════════════════════════════════════════════════
//  SHARED ERROR SHAPE
// ═══════════════════════════════════════════════════════════════════

public record ApiErrorResponse
{
    public string               TraceId   { get; init; } = string.Empty;
    public int                  StatusCode{ get; init; }
    public string               Message   { get; init; } = string.Empty;
    public IReadOnlyList<string>Errors    { get; init; } = [];
    public DateTime             Timestamp { get; init; } = DateTime.UtcNow;
}

// ═══════════════════════════════════════════════════════════════════
//  RULE ENGINE MODELS
// ═══════════════════════════════════════════════════════════════════

public class RuleSet
{
    public List<RuleDefinition> Rules { get; set; } = [];
}

/// <summary>
/// One rule stored in rules.json.
/// The condition is evaluated by a named C# function; the action is also a named C# method.
/// No expression strings — all logic lives in registered delegates.
/// </summary>
public class RuleDefinition
{
    public string     Name        { get; set; } = string.Empty;
    public string     Description { get; set; } = string.Empty;
    public bool       IsActive    { get; set; } = true;
    public int        Priority    { get; set; }

    /// <summary>
    /// Name of the registered condition function.
    /// The function signature is:  bool Condition(VaRRow row, RuleContext ctx)
    /// </summary>
    public string ConditionFn { get; set; } = string.Empty;

    /// <summary>
    /// Name of the registered action method.
    /// The method signature is:   void Action(VaRRow row, Dictionary&lt;string,string&gt; params)
    /// </summary>
    public string ActionFn { get; set; } = string.Empty;

    /// <summary>Arbitrary parameters forwarded to the action method.</summary>
    public Dictionary<string, string> ActionParameters { get; set; } = [];
}

/// <summary>
/// Immutable context passed to every condition function.
/// Gives conditions access to the full report snapshot.
/// </summary>
public record RuleContext(
    DateTime              ReportDate,
    string                RevalType,
    IReadOnlyList<VaRRow> AllRows
);

public class RuleEngineResult
{
    public int          TotalRulesEvaluated { get; set; }
    public int          RulesFired          { get; set; }
    public List<string> FiredRuleNames      { get; set; } = [];
}
