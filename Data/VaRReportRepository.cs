using System.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using ReportApi.Models;

namespace ReportApi.Data;

public interface IVaRReportRepository
{
    Task<IReadOnlyList<VaRRow>> GetVaRRowsAsync(
        DateTime reportDate, string revalType, CancellationToken ct = default);
}

public class VaRReportRepository : IVaRReportRepository
{
    // ── DataKey prefixes ─────────────────────────────────────────────
    // Net values:      DPG_VAR_Net_<HierarchyToken>
    // VaR limits:      DPG_VAR_VaR*_<HierarchyToken>
    private const string NetPrefix = "DPG_VAR_Net_";
    private const string VarPrefix = "DPG_VAR_VaR*_";

    // ── Hierarchy token → display name + depth ───────────────────────
    // Matches exactly what is in the DataKey suffix (after the prefix).
    private static readonly Dictionary<string, (string DisplayName, int Depth, bool IsSummary)> HierarchyMap
        = new(StringComparer.OrdinalIgnoreCase)
    {
        // Token                            DisplayName                       Depth  Summary
        ["Net"]                           = ("VaR",                           0,     true),
        ["HK Trading_HK"]                 = ("HK Trading (HK)",              2,     false),
        ["LN Trading_LN"]                 = ("LN Trading (LN)",              2,     false),
        ["NY Linear Trading_LATAM"]       = ("Linear Trading (LATAM)",       2,     false),
        ["NY Linear Trading_NYRates"]     = ("Linear Trading (NY Rates)",    2,     false),
        ["NY Non-Linear Trading_NYOption"]= ("Non-Linear Trading (NY Option)",2,    false),
    };

    // ── Display-order for rows in the final flat list ────────────────
    // Mirrors top-to-bottom order in the spreadsheet.
    private static readonly List<string> DisplayOrder = [
        "Net",
        "HK Trading_HK",
        "LN Trading_LN",
        "NY Linear Trading_LATAM",
        "NY Linear Trading_NYRates",
        "NY Non-Linear Trading_NYOption",
    ];

    private readonly string _connectionString;
    private readonly ILogger<VaRReportRepository> _logger;

    public VaRReportRepository(IConfiguration config, ILogger<VaRReportRepository> logger)
    {
        _connectionString = config.GetConnectionString("DefaultConnection")
            ?? throw new InvalidOperationException(
                "Connection string 'DefaultConnection' is not configured.");
        _logger = logger;
    }

    public async Task<IReadOnlyList<VaRRow>> GetVaRRowsAsync(
        DateTime reportDate, string revalType, CancellationToken ct = default)
    {
        // Pull both Net and VaR* rows for the given date/type in one round-trip.
        const string sql = """
            SELECT
                SystemDate,
                Site,
                RevalType,
                DataKey,
                Value,
                ValueTxt,
                RunTime
            FROM etl.TRCP1_DataDictionary
            WHERE SystemDate = @SystemDate
              AND RevalType  = @RevalType
              AND (   DataKey LIKE 'DPG_VAR_Net_%'
                   OR DataKey LIKE 'DPG_VAR_VaR*_%')
            ORDER BY DataKey;
            """;

        _logger.LogInformation(
            "Querying TRCP1_DataDictionary: SystemDate={Date}, RevalType={RevalType}",
            reportDate.ToString("yyyy-MM-dd"), revalType);

        await using var connection = new SqlConnection(_connectionString);

        var parameters = new DynamicParameters();
        parameters.Add("@SystemDate", reportDate.Date, DbType.Date);
        parameters.Add("@RevalType",  revalType,       DbType.String, size: 50);

        var rawRows = (await connection.QueryAsync<DataDictionaryRow>(
            new CommandDefinition(sql, parameters, cancellationToken: ct))).ToList();

        _logger.LogInformation("Raw rows returned: {Count}", rawRows.Count);

        return ParseToVaRRows(rawRows);
    }

    // ── Parsing ──────────────────────────────────────────────────────

    /// <summary>
    /// Pivots the flat DataKey rows into one <see cref="VaRRow"/> per hierarchy token,
    /// joining Net and VaRLimit values, then orders them for display.
    /// </summary>
    private IReadOnlyList<VaRRow> ParseToVaRRows(List<DataDictionaryRow> rawRows)
    {
        // Bucket raw rows by token
        var netByToken = new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase);
        var varByToken = new Dictionary<string, decimal?>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rawRows)
        {
            var (prefix, token) = ExtractToken(row.DataKey);
            if (token is null) continue;

            if (prefix == NetPrefix)
                netByToken[token] = row.Value;
            else if (prefix == VarPrefix)
                varByToken[token] = row.Value;
        }

        // Collect all tokens seen in either bucket
        var allTokens = netByToken.Keys.Union(varByToken.Keys, StringComparer.OrdinalIgnoreCase)
                                       .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var rowMap = new Dictionary<string, VaRRow>(StringComparer.OrdinalIgnoreCase);

        foreach (var token in allTokens)
        {
            if (!HierarchyMap.TryGetValue(token, out var meta))
            {
                // Unknown token — still expose it; derive display name from the token itself
                _logger.LogWarning("Unknown hierarchy token '{Token}' — using raw token as name.", token);
                meta = (DisplayName: TokenToDisplayName(token), Depth: 1, IsSummary: false);
            }

            rowMap[token] = new VaRRow
            {
                Hierarchy = meta.DisplayName,
                Depth     = meta.Depth,
                IsSummary = meta.IsSummary,
                Net       = netByToken.GetValueOrDefault(token),
                VaRLimit  = varByToken.GetValueOrDefault(token),
            };
        }

        // Return rows in defined display order; append any unmapped tokens at the end
        var ordered = new List<VaRRow>();

        foreach (var token in DisplayOrder)
            if (rowMap.TryGetValue(token, out var r))
                ordered.Add(r);

        foreach (var token in allTokens)
            if (!DisplayOrder.Contains(token, StringComparer.OrdinalIgnoreCase)
                && rowMap.TryGetValue(token, out var r))
                ordered.Add(r);

        return ordered.AsReadOnly();
    }

    /// <summary>
    /// Splits "DPG_VAR_Net_HK Trading_HK" → (prefix="DPG_VAR_Net_", token="HK Trading_HK").
    /// Returns (null, null) if the DataKey doesn't match any known prefix.
    /// </summary>
    private static (string? prefix, string? token) ExtractToken(string dataKey)
    {
        if (dataKey.StartsWith(NetPrefix, StringComparison.OrdinalIgnoreCase))
            return (NetPrefix, dataKey[NetPrefix.Length..]);

        if (dataKey.StartsWith(VarPrefix, StringComparison.OrdinalIgnoreCase))
            return (VarPrefix, dataKey[VarPrefix.Length..]);

        return (null, null);
    }

    /// <summary>Converts an unknown token like "NY Rates_NY" to "NY Rates (NY)".</summary>
    private static string TokenToDisplayName(string token)
    {
        var lastUnderscore = token.LastIndexOf('_');
        if (lastUnderscore > 0)
        {
            var suffix = token[(lastUnderscore + 1)..];
            var name   = token[..lastUnderscore];
            return $"{name} ({suffix})";
        }
        return token;
    }
}
