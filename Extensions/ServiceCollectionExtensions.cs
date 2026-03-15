using FluentValidation;
using ReportApi.Configuration;
using ReportApi.Data;
using ReportApi.Models;
using ReportApi.RuleEngine;
using ReportApi.Services;

namespace ReportApi.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddApplicationServices(this IServiceCollection services)
    {
        // ── Data layer ───────────────────────────────────────────────
        services.AddScoped<IVaRReportRepository, VaRReportRepository>();

        // ── Rule engine ──────────────────────────────────────────────
        // Loader is singleton — rules.json is cached in IMemoryCache
        services.AddSingleton<IRuleLoader, JsonRuleLoader>();

        // Registries are singleton — they hold only function dictionaries (no state)
        services.AddSingleton<IConditionRegistry<VaRRow, RuleContext>, VaRConditionRegistry>();
        services.AddSingleton<IActionRegistry<VaRRow>, VaRActionRegistry>();

        // Engine is scoped — one per request
        services.AddScoped<IRuleEngine<VaRRow, RuleContext>, VaRRuleEngine>();

        // ── Application services ─────────────────────────────────────
        services.AddScoped<IVaRReportService, VaRReportService>();

        return services;
    }

    public static IServiceCollection AddValidation(this IServiceCollection services)
    {
        services.AddValidatorsFromAssemblyContaining<VaRReportRequestValidator>();
        return services;
    }
}
