using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Console;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Trace;

namespace Kalla.Mcp.Hosting;

/// <summary>
/// Källa's service defaults, the part a hosted server needs (tools design §8.1, *Observability*): OpenTelemetry whose
/// traces continue from the caller's <c>traceparent</c>, JSON console logs outside Development, <c>/health/live</c>,
/// <c>/health/ready</c> and <c>/version</c>, the container health probe, no <c>Server</c> header and a request body limit.
/// A server in a repository of its own uses these; <c>kalla-mcp-kommun</c>, a service of Källa's own, uses
/// <c>Kalla.ServiceDefaults</c> instead, which give the same endpoints with the platform's telemetry.
/// </summary>
public static class ServerDefaults
{
    public const string LivePath = "/health/live";
    public const string ReadyPath = "/health/ready";

    private static readonly JsonSerializerOptions VersionJson = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// Runs the container health probe when started with <c>--health-check</c> (the image has no shell or curl) and sets
    /// the exit code. Returns <c>true</c> when the probe ran; the caller then returns without starting the host.
    /// </summary>
    public static async Task<bool> ExitIfHealthProbeAsync(string[] args)
    {
        if (args.Length != 1 || args[0] != "--health-check")
        {
            return false;
        }

        var url = Environment.GetEnvironmentVariable("FORS_HEALTHCHECK_URL") ?? "http://localhost:8080" + ReadyPath;
        using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
        try
        {
            using var response = await client.GetAsync(new Uri(url));
            Environment.ExitCode = response.IsSuccessStatusCode ? 0 : 1;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            Environment.ExitCode = 1;
        }

        return true;
    }

    public static WebApplicationBuilder AddServerDefaults(this WebApplicationBuilder builder, long maxRequestBodySize)
    {
        // Traces exist only to be exported: without an OTLP endpoint no tracer provider is registered.
        var telemetry = builder.Services.AddOpenTelemetry()
            .WithMetrics(metrics => metrics.AddAspNetCoreInstrumentation());
        if (!string.IsNullOrWhiteSpace(builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
        {
            telemetry.WithTracing(tracing => tracing
                .AddSource(builder.Environment.ApplicationName)
                .AddAspNetCoreInstrumentation(o =>
                {
                    o.Filter = http => !http.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase);
                    // Never record query strings; they could contain identifiers.
                    o.EnrichWithHttpRequest = (activity, _) => activity.SetTag("url.query", null);
                }));
            telemetry.UseOtlpExporter();
        }

        // JSON escapes line breaks, so a value that reaches a log message cannot forge a log line. Tool arguments are
        // never logged (ToolCallGuard).
        if (!builder.Environment.IsDevelopment())
        {
            builder.Services.Configure<ConsoleLoggerOptions>(o => o.FormatterName ??= ConsoleFormatterNames.Json);
        }

        builder.Services.AddHealthChecks().AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);
        builder.Services.AddProblemDetails();
        builder.WebHost.ConfigureKestrel(o =>
        {
            o.AddServerHeader = false;
            o.Limits.MaxRequestBodySize = maxRequestBodySize;
        });
        return builder;
    }

    /// <summary>Errors without details, HSTS outside Development, <c>nosniff</c>, and <c>no-store</c> on <c>/mcp</c>.</summary>
    public static WebApplication UseServerDefaults(this WebApplication app)
    {
        app.UseExceptionHandler();
        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
        }

        app.Use((http, next) =>
        {
            http.Response.Headers.XContentTypeOptions = "nosniff";
            http.Response.Headers.XFrameOptions = "DENY";
            if (http.Request.Path.StartsWithSegments("/mcp", StringComparison.OrdinalIgnoreCase))
            {
                http.Response.Headers.CacheControl = "no-store";
            }

            return next(http);
        });
        return app;
    }

    /// <summary><c>/health/live</c> (process up), <c>/health/ready</c> (dependencies OK) and <c>/version</c>, without a token.</summary>
    public static WebApplication MapServerEndpoints(this WebApplication app)
    {
        app.MapHealthChecks(LivePath, new HealthCheckOptions { Predicate = r => r.Tags.Contains("live") });
        app.MapHealthChecks(ReadyPath);
        app.MapGet("/version", () => Results.Json(new
        {
            application = app.Environment.ApplicationName,
            version = Assembly.GetEntryAssembly()?.GetName().Version?.ToString(),
            informationalVersion = InformationalVersion,
        }, VersionJson));
        return app;
    }

    /// <summary>The release's SemVer with the commit suffix, as the build stamped it.</summary>
    public static string InformationalVersion =>
        typeof(ServerDefaults).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.0.0";
}
