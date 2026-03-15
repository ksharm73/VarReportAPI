using ReportApi.Data;
using ReportApi.Models;
using ReportApi.RuleEngine;

namespace ReportApi.Services;

public interface IVaRReportService
{
    Task<VaRReportResponse> GetReportAsync(
        VaRReportRequest request, CancellationToken ct = default);
}

public class VaRReportService : IVaRReportService
{
    private readonly IVaRReportRepository _repository;
    private readonly IRuleEngine<VaRRow, RuleContext> _ruleEngine;
    private readonly ILogger<VaRReportService> _logger;

    public VaRReportService(
        IVaRReportRepository repository,
        IRuleEngine<VaRRow, RuleContext> ruleEngine,
        ILogger<VaRReportService> logger)
    {
        _repository  = repository;
        _ruleEngine  = ruleEngine;
        _logger      = logger;
    }

    public async Task<VaRReportResponse> GetReportAsync(
        VaRReportRequest request, CancellationToken ct = default)
    {
        _logger.LogInformation(
            "Generating VaR report — Date={Date}, RevalType={Type}",
            request.ReportDate.ToString("yyyy-MM-dd"), request.RevalType);

        // 1. Fetch rows from etl.TRCP1_DataDictionary (already pivoted to VaRRow list)
        var rows = await _repository.GetVaRRowsAsync(
            request.ReportDate, request.RevalType, ct);

        if (rows.Count == 0)
        {
            _logger.LogWarning("No data found for the given parameters.");
            return new VaRReportResponse
            {
                Success      = true,
                Message      = "No records found for the specified parameters.",
                ReportDate   = request.ReportDate,
                RevalType    = request.RevalType,
                TotalRows    = 0,
                RulesApplied = 0,
                Rows         = []
            };
        }

        // 2. Build the immutable context once — shared across all rule evaluations.
        //    Conditions that need cross-row data (e.g. IsMaxNetInReport) use this.
        var context = new RuleContext(
            ReportDate: request.ReportDate,
            RevalType:  request.RevalType,
            AllRows:    rows);

        // 3. Apply rule engine row by row
        int totalFired = 0;

        foreach (var row in rows)
        {
            var result = await _ruleEngine.ApplyRulesAsync(row, context, ct);
            totalFired += result.RulesFired;
        }

        _logger.LogInformation(
            "Report complete — Rows={Count}, RulesFired={Fired}",
            rows.Count, totalFired);

        return new VaRReportResponse
        {
            Success      = true,
            Message      = "VaR report generated successfully.",
            ReportDate   = request.ReportDate,
            RevalType    = request.RevalType,
            TotalRows    = rows.Count,
            RulesApplied = totalFired,
            Rows         = rows
        };
    }
}
