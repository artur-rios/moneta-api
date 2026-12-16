using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;

namespace ArturRios.Moneta.WebApi.Metrics;

/// <summary>
///     The metrics pipeline (Operations &amp; Infrastructure Document §4, IR-11): OpenTelemetry's ASP.NET Core and
///     HTTP client instrumentation, and the runtime's, Kestrel's, EF Core's and Npgsql's own meters, exported for
///     Prometheus on the metrics port.
/// </summary>
public static class MetricsConfiguration
{
    public const string ServiceName = "moneta-api";

    private static readonly string[] s_meters =
    [
        "System.Runtime",
        "Microsoft.AspNetCore.Server.Kestrel",
        "Microsoft.EntityFrameworkCore",
        "Npgsql"
    ];

    public static IServiceCollection AddMonetaMetrics(this IServiceCollection services, MetricsOptions options)
    {
        if (!options.Enabled)
        {
            return services;
        }

        services.AddOpenTelemetry()
            .ConfigureResource(resource => resource.AddService(ServiceName))
            .WithMetrics(metrics => metrics
                .AddAspNetCoreInstrumentation()
                .AddHttpClientInstrumentation()
                .AddMeter(s_meters)
                .AddPrometheusExporter());

        return services;
    }

    /// <summary>
    ///     Answers every request on the metrics port, and nothing else: the scrape, the internal health report,
    ///     or a 404. Requests on the public port fall through, <c>/metrics</c> and <c>/internal/health</c>
    ///     included, and find no such endpoint there.
    /// </summary>
    public static IApplicationBuilder UseMonetaMetrics(this IApplicationBuilder app, MetricsOptions options)
    {
        if (!options.Enabled)
        {
            return app;
        }

        app.UseOpenTelemetryPrometheusScrapingEndpoint(options.IsScrapeRequest);

        app.MapWhen(options.IsInternalHealthRequest, health => health.Run(InternalHealthEndpoint.HandleAsync));

        app.MapWhen(options.IsMetricsPort, closed => closed.Run(context =>
        {
            context.Response.StatusCode = StatusCodes.Status404NotFound;

            return Task.CompletedTask;
        }));

        return app;
    }
}
