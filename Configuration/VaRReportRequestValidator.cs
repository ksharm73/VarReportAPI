using FluentValidation;
using ReportApi.Models;

namespace ReportApi.Configuration;

public class VaRReportRequestValidator : AbstractValidator<VaRReportRequest>
{
    // Matches the RevalType values seen in TRCP1_DataDictionary
    private static readonly string[] AllowedRevalTypes = ["EOD", "INTRADAY", "10DAY", "WEEKLY"];

    public VaRReportRequestValidator()
    {
        RuleFor(x => x.ReportDate)
            .NotEmpty().WithMessage("ReportDate is required.")
            .LessThanOrEqualTo(DateTime.UtcNow.Date.AddDays(1))
                .WithMessage("ReportDate cannot be in the future.");

        RuleFor(x => x.RevalType)
            .NotEmpty().WithMessage("RevalType is required.")
            .Must(t => AllowedRevalTypes.Contains(t.ToUpperInvariant()))
                .WithMessage($"RevalType must be one of: {string.Join(", ", AllowedRevalTypes)}.");
    }
}
