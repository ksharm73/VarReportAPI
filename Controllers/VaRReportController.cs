using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using ReportApi.Models;
using ReportApi.Services;

namespace ReportApi.Controllers;

/// <summary>
/// Reads VaR data from etl.TRCP1_DataDictionary and returns enriched
/// flat JSON key-value rows suitable for direct table rendering.
/// </summary>
[ApiController]
[Route("api/v1/[controller]")]
[Produces("application/json")]
public class VaRReportController : ControllerBase
{
    private readonly IVaRReportService _service;
    private readonly IValidator<VaRReportRequest> _validator;
    private readonly ILogger<VaRReportController> _logger;

    public VaRReportController(
        IVaRReportService service,
        IValidator<VaRReportRequest> validator,
        ILogger<VaRReportController> logger)
    {
        _service   = service;
        _validator = validator;
        _logger    = logger;
    }

    /// <summary>
    /// Returns a flat JSON array of VaR rows (hierarchy | net | vaRLimit | rule annotations).
    /// Maps DataKey patterns from etl.TRCP1_DataDictionary:
    ///   DPG_VAR_Net_*   → net value
    ///   DPG_VAR_VaR*_*  → vaRLimit value
    /// </summary>
    /// <param name="reportDate">SystemDate in the source table (yyyy-MM-dd).</param>
    /// <param name="revalType">RevalType in the source table (e.g. EOD).</param>
    [HttpGet]
    [ProducesResponseType(typeof(VaRReportResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse),  StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse),  StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> GetReport(
        [FromQuery] DateTime    reportDate,
        [FromQuery] string      revalType,
        CancellationToken       ct)
    {
        var request    = new VaRReportRequest { ReportDate = reportDate, RevalType = revalType };
        var validation = await _validator.ValidateAsync(request, ct);

        if (!validation.IsValid)
        {
            _logger.LogWarning("Validation failed: {Errors}",
                string.Join("; ", validation.Errors.Select(e => e.ErrorMessage)));

            return BadRequest(new ApiErrorResponse
            {
                TraceId    = HttpContext.TraceIdentifier,
                StatusCode = StatusCodes.Status400BadRequest,
                Message    = "Validation failed.",
                Errors     = validation.Errors.Select(e => e.ErrorMessage).ToList().AsReadOnly()
            });
        }

        var response = await _service.GetReportAsync(request, ct);
        return Ok(response);
    }

    /// <summary>POST variant — same behaviour, parameters supplied in JSON body.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(VaRReportResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse),  StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> GetReportPost(
        [FromBody]    VaRReportRequest request,
        CancellationToken              ct)
    {
        var validation = await _validator.ValidateAsync(request, ct);
        if (!validation.IsValid)
            return BadRequest(new ApiErrorResponse
            {
                TraceId    = HttpContext.TraceIdentifier,
                StatusCode = StatusCodes.Status400BadRequest,
                Message    = "Validation failed.",
                Errors     = validation.Errors.Select(e => e.ErrorMessage).ToList().AsReadOnly()
            });

        var response = await _service.GetReportAsync(request, ct);
        return Ok(response);
    }
}
