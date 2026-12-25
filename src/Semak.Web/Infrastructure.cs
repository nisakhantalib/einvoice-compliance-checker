using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Semak.Core;

namespace Semak.Web;

/// <summary>
/// Gives every request a reference code. The same code is in the response header, in every log line
/// for that request, and on the error page, so support can go from a user's screenshot to the logs.
/// </summary>
public class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-Id";
    public const string ItemKey = "CorrelationId";

    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].ToString();
        var id = IsSafe(incoming) ? incoming : Guid.NewGuid().ToString("N").Substring(0, 12).ToUpperInvariant();

        context.Items[ItemKey] = id;
        context.Response.Headers[HeaderName] = id;

        using (_logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = id }))
        {
            await _next(context);
        }
    }

    public static string Get(HttpContext context) => context.Items[ItemKey] as string ?? "";

    private static bool IsSafe(string value) =>
        value.Length is > 0 and <= 40 && value.All(c => char.IsAsciiLetterOrDigit(c) || c == '-');
}

public class SecurityHeadersMiddleware
{
    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext context)
    {
        var headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["X-Frame-Options"] = "DENY";
        headers["Referrer-Policy"] = "same-origin";
        // Only this site's own scripts, styles and fonts may load. Inline style attributes are used for bar widths.
        headers["Content-Security-Policy"] =
            "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; frame-ancestors 'none'; form-action 'self'";
        return _next(context);
    }
}

public class DatabaseHealthCheck : IHealthCheck
{
    private readonly IBatchRepository _batches;

    public DatabaseHealthCheck(IBatchRepository batches)
    {
        _batches = batches;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await _batches.CanConnectAsync(cancellationToken)
            ? HealthCheckResult.Healthy("The database answered.")
            : HealthCheckResult.Unhealthy("The database did not answer.");
}

public class DocumentStoreHealthCheck : IHealthCheck
{
    private readonly IDocumentStore _documents;

    public DocumentStoreHealthCheck(IDocumentStore documents)
    {
        _documents = documents;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        await _documents.PingAsync(cancellationToken)
            ? HealthCheckResult.Healthy(_documents.Name + " answered.")
            : HealthCheckResult.Unhealthy(_documents.Name + " did not answer.");
}

public static class HealthEndpoint
{
    public static readonly HealthCheckOptions Options = new()
    {
        ResponseWriter = async (context, report) =>
        {
            context.Response.ContentType = "application/json";
            var body = new
            {
                status = report.Status.ToString(),
                checks = report.Entries.Select(entry => new
                {
                    name = entry.Key,
                    status = entry.Value.Status.ToString(),
                    description = entry.Value.Description,
                    milliseconds = (int)entry.Value.Duration.TotalMilliseconds
                })
            };
            await context.Response.WriteAsync(JsonSerializer.Serialize(body));
        }
    };
}

/// <summary>
/// For the public demo only. The demo's storage is wiped whenever the host restarts it,
/// so when "Demo:SeedSample" is true and no batch exists, the sample file is checked at start-up.
/// </summary>
public static class DemoSeed
{
    public static async Task LoadSampleAsync(WebApplication app)
    {
        if (!app.Configuration.GetValue<bool>("Demo:SeedSample")) return;

        using var scope = app.Services.CreateScope();
        try
        {
            var batches = scope.ServiceProvider.GetRequiredService<IBatchRepository>();
            if (await batches.GetLatestAsync() is not null) return;

            var path = Path.Combine(app.Environment.WebRootPath ?? "wwwroot", "sample", "sample_invoices.csv");
            if (!File.Exists(path)) return;

            var service = scope.ServiceProvider.GetRequiredService<BatchService>();
            await service.ImportAsync("sample_invoices.csv", await File.ReadAllTextAsync(path), "demo");
        }
        catch (Exception ex)
        {
            // A failed seed must not stop the site from starting.
            app.Logger.LogError(ex, "Could not load the sample file for the demo");
        }
    }
}

/// <summary>Words, colours and number formats used by the views. Kept in one place so every screen says the same thing.</summary>
public static class Ui
{
    private static readonly CultureInfo English = CultureInfo.GetCultureInfo("en-GB");

    public static string SeverityLabel(Severity severity) => severity switch
    {
        Severity.Error => "Must be fixed",
        Severity.Warning => "Needs a check",
        _ => "Worth knowing"
    };

    public static string SeverityCss(Severity severity) => severity switch
    {
        Severity.Error => "error",
        Severity.Warning => "warning",
        _ => "info"
    };

    public static string StatusLabel(CaseStatus status) => status switch
    {
        CaseStatus.Open => "Open",
        CaseStatus.InReview => "In review",
        CaseStatus.Resolved => "Resolved",
        _ => "Dismissed"
    };

    public static string StatusCss(CaseStatus status) => status switch
    {
        CaseStatus.Open => "open",
        CaseStatus.InReview => "inreview",
        CaseStatus.Resolved => "resolved",
        _ => "dismissed"
    };

    public static string TickCss(Severity? severity) => severity switch
    {
        Severity.Error => "t-error",
        Severity.Warning => "t-warning",
        _ => ""
    };

    public static string Money(decimal? value, string? currency = "MYR")
    {
        if (value is null) return "(empty)";
        var symbol = string.IsNullOrEmpty(currency) || currency == "MYR" ? "RM" : currency;
        return symbol + " " + value.Value.ToString("N2", English);
    }

    public static string Number(decimal? value) => value is null ? "(empty)" : value.Value.ToString("0.####", English);

    /// <summary>Shows a stored UTC time as Malaysia time.</summary>
    public static string Local(DateTime? utc) =>
        utc is null ? "(empty)" : MalaysiaTime.FromUtc(utc.Value).ToString("d MMM yyyy, HH:mm", English);

    public static string Utc(DateTime? utc) =>
        utc is null ? "(empty)" : utc.Value.ToString("d MMM yyyy, HH:mm", English);

    public static string Percent(int part, int whole) =>
        whole <= 0 ? "0%" : (part * 100.0 / whole).ToString("0.#", English) + "%";

    public static int Width(int part, int whole, int largest) =>
        largest <= 0 ? 0 : Math.Clamp((int)Math.Round(part * 100.0 / largest), part > 0 ? 3 : 0, 100);

    public static string Plural(int count, string one, string many) => count == 1 ? $"1 {one}" : $"{count:N0} {many}";
}
