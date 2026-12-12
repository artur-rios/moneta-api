using ArturRios.Moneta.Infrastructure.Configuration;
using Serilog;
using Serilog.Core;
using Serilog.Events;
using Serilog.Extensions.Logging;
using Serilog.Formatting.Json;

namespace ArturRios.Moneta.WebApi.Configuration;

/// <summary>
///     The API's log (Operations &amp; Infrastructure Document §4): structured JSON on the console, which the
///     host's Loki collects, and in daily files under <c>MONETA_LOG_PATH</c>, kept
///     <c>MONETA_LOG_RETENTION_DAYS</c> days.
/// </summary>
/// <remarks>
///     <para>
///         <b>What is turned down, and why (IR-27).</b> ASP.NET Core's hosting diagnostics log each request's full
///         address at Information, query string included, and a customer's single-use session link carries its
///         secret there: <c>Microsoft.AspNetCore</c> logs from Warning up. The same holds for the HTTP clients' own
///         request logging, removed from the Heimdall and Hermes clients and held at Warning here for any other client,
///         Stripe's gateway included. EF Core's command log goes to Warning as well: it is noise at Information, and it
///         never logs parameter values, sensitive data logging being off.
///     </para>
///     <para>
///         The API's own Information lines (requests started, jobs, payments) stay; every line carries the request's
///         trace identifier.
///     </para>
/// </remarks>
public static class LoggingConfiguration
{
    /// <summary>
    ///     The logger the server runs with, writing to the console and the rolling files, and to the
    ///     <c>ILoggerProvider</c>s in <paramref name="providers" />, after the level overrides.
    /// </summary>
    public static Logger Create(string logPath, TimeSpan retention, LoggerProviderCollection? providers = null)
    {
        var configuration = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.AspNetCore", LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", LogEventLevel.Warning)
            .MinimumLevel.Override("System.Net.Http.HttpClient", LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.Console(new JsonFormatter())
            .WriteTo.File(
                new JsonFormatter(),
                Path.Combine(logPath, "log-.json"),
                rollingInterval: RollingInterval.Day,
                retainedFileTimeLimit: retention);

        if (providers is not null)
        {
            configuration.WriteTo.Providers(providers);
        }

        return configuration.CreateLogger();
    }

    /// <summary>
    ///     Sets the global logger from the environment's settings. Read leniently: a wrong value here falls back
    ///     to its default, and the settings check names it a moment later, in the log this opens.
    /// </summary>
    public static void Configure(LoggerProviderCollection? providers = null)
    {
        var settings = new SettingsReader(Environment.GetEnvironmentVariable);
        var path = settings.Optional(ServerSettings.LogPathVariable) ?? "logs";
        var days = settings.Number(ServerSettings.LogRetentionDaysVariable, ServerSettings.DefaultLogRetentionDays, 1, 3650);

        Log.Logger = Create(path, TimeSpan.FromDays(days), providers);
    }
}
