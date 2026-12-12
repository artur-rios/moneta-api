using ArturRios.Moneta.WebApi.Metrics;

namespace ArturRios.Moneta.WebApi.Configuration;

/// <summary>
///     What runs ahead of Util.WebApi's standard pipeline, which has no place for it: the metrics port's own endpoints,
///     and the forwarded headers of the trusted proxies.
/// </summary>
public sealed class EdgePipeline(MetricsOptions metrics) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        // First, so nothing on the metrics port reaches the API: no authentication, no rate limit, no CORS.
        app.UseMonetaMetrics(metrics);

        // Before anything reads the caller's address or scheme. The standard pipeline runs it again; by then the
        // trusted hop is consumed, so the second run changes nothing.
        app.UseForwardedHeaders();

        next(app);
    };
}
