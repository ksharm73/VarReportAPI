using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.OpenApi.Models;
using ReportApi.Extensions;
using ReportApi.Middleware;
using Serilog;

// ── Bootstrap Serilog early ──────────────────────────────────────────
Log.Logger = new LoggerConfiguration()
    .WriteTo.Console()
    .CreateBootstrapLogger();

try
{
    var builder = WebApplication.CreateBuilder(args);

    // ── Serilog ──────────────────────────────────────────────────────
    builder.Host.UseSerilog((ctx, services, config) =>
        config
            .ReadFrom.Configuration(ctx.Configuration)
            .ReadFrom.Services(services)
            .WriteTo.Console()
            .WriteTo.File("logs/reportapi-.log",
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14));

    // ── Controllers ──────────────────────────────────────────────────
    builder.Services
        .AddControllers()
        .AddJsonOptions(opt =>
        {
            opt.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            opt.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            opt.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
        });

    // ── API Explorer / Swagger ───────────────────────────────────────
    builder.Services.AddEndpointsApiExplorer();
    builder.Services.AddSwaggerGen(opt =>
    {
        opt.SwaggerDoc("v1", new OpenApiInfo
        {
            Title       = "Report API",
            Version     = "v1",
            Description = "Returns report data enriched with a configurable JSON-driven rule engine."
        });

        var xmlFile = $"{Assembly.GetExecutingAssembly().GetName().Name}.xml";
        var xmlPath = Path.Combine(AppContext.BaseDirectory, xmlFile);
        if (File.Exists(xmlPath))
            opt.IncludeXmlComments(xmlPath);
    });

    // ── Caching ──────────────────────────────────────────────────────
    builder.Services.AddMemoryCache();

    // ── Application Services ─────────────────────────────────────────
    builder.Services
        .AddApplicationServices()
        .AddValidation();

    // ── Health checks ────────────────────────────────────────────────
    builder.Services.AddHealthChecks();

    // ── CORS (adjust origins for production) ─────────────────────────
    builder.Services.AddCors(opt =>
        opt.AddDefaultPolicy(policy =>
            policy.AllowAnyOrigin()
                  .AllowAnyHeader()
                  .AllowAnyMethod()));

    // ── Build ────────────────────────────────────────────────────────
    var app = builder.Build();

    // ── Middleware Pipeline ──────────────────────────────────────────
    app.UseMiddleware<GlobalExceptionMiddleware>();

    if (app.Environment.IsDevelopment())
    {
        app.UseSwagger();
        app.UseSwaggerUI(opt => opt.SwaggerEndpoint("/swagger/v1/swagger.json", "Report API v1"));
    }

    app.UseSerilogRequestLogging(opt =>
    {
        opt.MessageTemplate =
            "HTTP {RequestMethod} {RequestPath} responded {StatusCode} in {Elapsed:0.0000} ms";
    });

    app.UseHttpsRedirection();
    app.UseCors();
    app.UseAuthorization();

    app.MapControllers();
    app.MapHealthChecks("/health");

    app.Run();
}
catch (Exception ex)
{
    Log.Fatal(ex, "Application failed to start.");
}
finally
{
    Log.CloseAndFlush();
}
