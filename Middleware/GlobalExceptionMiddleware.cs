using System.Net;
using System.Text.Json;
using ReportApi.Models;

namespace ReportApi.Middleware;

public class GlobalExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;

    public GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
    {
        _next   = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled exception: {Message}", ex.Message);
            await HandleExceptionAsync(context, ex);
        }
    }

    private static async Task HandleExceptionAsync(HttpContext context, Exception exception)
    {
        context.Response.ContentType = "application/json";

        var (statusCode, message) = exception switch
        {
            FileNotFoundException    => (HttpStatusCode.InternalServerError, "A required configuration file is missing."),
            InvalidOperationException=> (HttpStatusCode.InternalServerError, exception.Message),
            ArgumentException        => (HttpStatusCode.BadRequest,          exception.Message),
            OperationCanceledException => (HttpStatusCode.ServiceUnavailable, "Request was cancelled."),
            _                        => (HttpStatusCode.InternalServerError, "An unexpected error occurred.")
        };

        context.Response.StatusCode = (int)statusCode;

        var error = new ApiErrorResponse
        {
            TraceId    = context.TraceIdentifier,
            StatusCode = (int)statusCode,
            Message    = message
        };

        var json = JsonSerializer.Serialize(error,
            new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

        await context.Response.WriteAsync(json);
    }
}
