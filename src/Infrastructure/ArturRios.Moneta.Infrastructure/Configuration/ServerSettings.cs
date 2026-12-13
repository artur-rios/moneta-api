using System.Net;
using ArturRios.Moneta.Infrastructure.RateLimiting;

namespace ArturRios.Moneta.Infrastructure.Configuration;

/// <summary>
///     Every setting the server reads at start-up (Operations &amp; Infrastructure Document §3), read and checked in
///     one pass, so start-up and <c>--validate-configuration</c> name every problem at once (IR-04).
/// </summary>
public sealed class ServerSettings
{
    public const string LogPathVariable = "MONETA_LOG_PATH";
    public const string LogRetentionDaysVariable = "MONETA_LOG_RETENTION_DAYS";
    public const string MetricsPortVariable = "MONETA_METRICS_PORT";
    public const string CorsOriginsVariable = "MONETA_CORS_ORIGINS";

    /// <summary>
    ///     The reverse proxies whose <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c> are believed (IR-02): addresses
    ///     and CIDR networks, comma-separated. Without one, every caller is seen, rate limited and logged as the proxy.
    /// </summary>
    public const string TrustedProxiesVariable = "MONETA_TRUSTED_PROXIES";

    /// <summary>
    ///     <c>true</c> when Cloudflare's proxy stands in front of the trusted proxy: the visitor is then the entry of
    ///     <c>X-Forwarded-For</c> just before the last, which is a Cloudflare address shared by unrelated visitors.
    /// </summary>
    public const string CloudflareProxiedVariable = "MONETA_CLOUDFLARE_PROXIED";

    public const int DefaultMetricsPort = 9464;
    public const int DefaultLogRetentionDays = 30;

    public required DatabaseSettings Database { get; init; }
    public required SecretsSettings Secrets { get; init; }
    public required HeimdallSettings Heimdall { get; init; }
    public required CustomerSessionSettings CustomerSessions { get; init; }
    public required HermesSettings Hermes { get; init; }
    public required PublicAddressSettings PublicAddresses { get; init; }
    public required SchedulerSettings Scheduler { get; init; }
    public required BillingTimingSettings BillingTiming { get; init; }
    public required WebhookDeliverySettings Webhooks { get; init; }
    public required IdempotencySettings Idempotency { get; init; }
    public required OutboundHttpSettings OutboundHttp { get; init; }
    public required RateLimitSettings RateLimits { get; init; }

    public string LogPath { get; init; } = "logs";
    public TimeSpan LogRetention { get; init; } = TimeSpan.FromDays(DefaultLogRetentionDays);

    /// <summary>The private metrics port, or <c>0</c> when metrics and detailed health are off.</summary>
    public int MetricsPort { get; init; } = DefaultMetricsPort;

    /// <summary><c>moneta-ui</c>'s origins, as the browser sends them (<c>https://moneta.example</c>).</summary>
    public IReadOnlyList<string> CorsOrigins { get; init; } = [];

    public IReadOnlyList<IPAddress> TrustedProxies { get; init; } = [];
    public IReadOnlyList<System.Net.IPNetwork> TrustedNetworks { get; init; } = [];

    /// <summary>Whether <see cref="CloudflareProxiedVariable" /> says Cloudflare's proxy is in front.</summary>
    public bool BehindCloudflare { get; init; }

    /// <summary>What is wrong with the settings; empty when the server may start.</summary>
    public IReadOnlyList<string> Problems { get; init; } = [];

    public bool IsValid => Problems.Count == 0;

    public static ServerSettings FromEnvironment() => Read(SettingsReader.FromEnvironment());

    public static ServerSettings Read(SettingsReader settings)
    {
        var database = DatabaseSettings.Read(settings);
        var secrets = SecretsSettings.Read(settings);
        var heimdall = HeimdallSettings.Read(settings);
        var customerSessions = CustomerSessionSettings.Read(settings);
        var hermes = HermesSettings.Read(settings);
        var addresses = PublicAddressSettings.Read(settings);
        var scheduler = SchedulerSettings.Read(settings);
        var billingTiming = BillingTimingSettings.Read(settings);
        var webhooks = WebhookDeliverySettings.Read(settings);
        var idempotency = IdempotencySettings.Read(settings);
        var outboundHttp = OutboundHttpSettings.Read(settings);
        var rateLimits = RateLimitSettings.Read(settings);
        var logPath = settings.Optional(LogPathVariable) ?? "logs";
        var logRetention = TimeSpan.FromDays(settings.Number(LogRetentionDaysVariable, DefaultLogRetentionDays, 1, 3650));
        var metricsPort = (int)settings.Number(MetricsPortVariable, DefaultMetricsPort, 0, 65535);
        var origins = ReadOrigins(settings);
        var (proxies, networks) = ReadProxies(settings);
        var behindCloudflare = settings.Flag(CloudflareProxiedVariable, false);

        return new ServerSettings
        {
            Database = database,
            Secrets = secrets,
            Heimdall = heimdall,
            CustomerSessions = customerSessions,
            Hermes = hermes,
            PublicAddresses = addresses,
            Scheduler = scheduler,
            BillingTiming = billingTiming,
            Webhooks = webhooks,
            Idempotency = idempotency,
            OutboundHttp = outboundHttp,
            RateLimits = rateLimits,
            LogPath = logPath,
            LogRetention = logRetention,
            MetricsPort = metricsPort,
            CorsOrigins = origins,
            TrustedProxies = proxies,
            TrustedNetworks = networks,
            BehindCloudflare = behindCloudflare,
            Problems = [.. settings.Problems]
        };
    }

    /// <summary>Throws <see cref="InvalidConfigurationException" /> when <see cref="Problems" /> is not empty.</summary>
    public ServerSettings EnsureValid() => IsValid ? this : throw new InvalidConfigurationException(Problems);

    private static List<string> ReadOrigins(SettingsReader settings)
    {
        List<string> origins = [];

        foreach (var entry in Entries(settings.Optional(CorsOriginsVariable)))
        {
            if (Uri.TryCreate(entry, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
                                                                   && uri.AbsolutePath == "/" && uri.Query.Length == 0)
            {
                origins.Add(uri.GetLeftPart(UriPartial.Authority));
            }
            else
            {
                settings.Problem(CorsOriginsVariable, "holds an entry that is not an origin such as https://moneta.example");
            }
        }

        return origins;
    }

    private static (List<IPAddress>, List<System.Net.IPNetwork>) ReadProxies(SettingsReader settings)
    {
        List<IPAddress> proxies = [];
        List<System.Net.IPNetwork> networks = [];

        foreach (var entry in Entries(settings.Optional(TrustedProxiesVariable)))
        {
            if (entry.Contains('/') && System.Net.IPNetwork.TryParse(entry, out var network))
            {
                networks.Add(network);
            }
            else if (!entry.Contains('/') && IPAddress.TryParse(entry, out var address))
            {
                proxies.Add(address);
            }
            else
            {
                settings.Problem(TrustedProxiesVariable, "holds an entry that is neither an address nor a CIDR network");
            }
        }

        return (proxies, networks);
    }

    private static string[] Entries(string? value) =>
        (value ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}
