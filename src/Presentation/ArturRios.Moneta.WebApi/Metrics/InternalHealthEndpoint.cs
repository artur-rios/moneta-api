using System.Text.Json;
using ArturRios.Mediator.Query;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Health;

namespace ArturRios.Moneta.WebApi.Metrics;

/// <summary>
///     <c>GET /internal/health</c> on the metrics port (Operations &amp; Infrastructure Document §5): every check,
///     Heimdall's, Hermes' and the scheduler's included, with how long each took.
/// </summary>
/// <remarks>
///     <para>The body:</para>
///     <code>
/// {
///   "status": "Healthy | Degraded | Unhealthy",
///   "checks": { "database": "…", "secrets": "…", "heimdall": "…", "hermes": "…", "scheduler": "…" },
///   "durationsMs": { "database": 3, "secrets": 0, "heimdall": 12, "hermes": 9, "scheduler": 0 },
///   "services": [ { "name": "database", "status": "…" }, … ]
/// }
///     </code>
///     <para>
///         <c>checks</c> and <c>durationsMs</c> are the Operations &amp; Infrastructure Document's §5.2;
///         <c>services</c> holds the same checks as yggdrasil's status API reads a detailed health report (its
///         status-api.md, "Details and integrations"), so the console can show them and the catalog's
///         integrations with Heimdall and Hermes, which name the <c>heimdall</c> and <c>hermes</c> entries.
///     </para>
///     <para>
///         200 unless the API is unhealthy, 503 then. A failing Heimdall or Hermes makes it degraded, not
///         unhealthy; a stalled scheduler makes it unhealthy. The report is kept <see cref="CacheFor" />, so a scraper
///         polling it hard does not turn into load on Heimdall and Hermes.
///     </para>
/// </remarks>
public static class InternalHealthEndpoint
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(5);

    public static async Task HandleAsync(HttpContext context)
    {
        try
        {
            var report = await context.RequestServices.GetRequiredService<Reports>().GetAsync(context.RequestAborted);

            context.Response.StatusCode = report.Status == HealthStatuses.Unhealthy
                ? StatusCodes.Status503ServiceUnavailable
                : StatusCodes.Status200OK;

            await context.Response.WriteAsJsonAsync(report, JsonSerializerOptions.Web, context.RequestAborted);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The caller left; this branch runs ahead of the exception middleware, and hanging up must not write
            // to the log.
        }
    }

    /// <summary>The report, as served.</summary>
    public sealed record Report(
        string Status,
        IReadOnlyDictionary<string, string> Checks,
        IReadOnlyDictionary<string, long> DurationsMs,
        IReadOnlyList<ServiceEntry> Services);

    /// <summary>One check, as yggdrasil's status API reads it.</summary>
    public sealed record ServiceEntry(string Name, string Status);

    /// <summary>Runs the report, at most once per <see cref="CacheFor" />, whoever asks.</summary>
    public sealed class Reports(IServiceScopeFactory scopes, TimeProvider clock)
    {
        // The mediator needs only the scope factory, so a singleton can hold its own.
        private readonly QueryMediator _queries = new(scopes);

        private readonly SemaphoreSlim _gate = new(1, 1);
        private Report? _last;
        private DateTimeOffset _at;

        public async Task<Report> GetAsync(CancellationToken cancellationToken)
        {
            await _gate.WaitAsync(cancellationToken);

            try
            {
                if (_last is not null && clock.GetUtcNow() - _at < CacheFor)
                {
                    return _last;
                }

                var result = await _queries.ExecuteQueryAsync<GetHealthReportQuery, HealthReportQueryOutput>(
                    new GetHealthReportQuery { IncludeInternal = true }, CancellationToken.None);

                var output = result.Data!;

                _last = new Report(
                    output.Status,
                    output.Checks.ToDictionary(check => check.Name, check => check.Status),
                    output.Checks.ToDictionary(check => check.Name, check => (long)Math.Round(check.Duration.TotalMilliseconds)),
                    [.. output.Checks.Select(check => new ServiceEntry(check.Name, check.Status))]);
                _at = clock.GetUtcNow();

                return _last;
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}
