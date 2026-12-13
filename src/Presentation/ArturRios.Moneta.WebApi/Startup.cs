using ArturRios.Data.PostgreSql;
using ArturRios.Data.Relational.Core.DependencyInjection;
using ArturRios.Moneta.Command.Registration;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Registration;
using ArturRios.Moneta.Query.Registration;
using ArturRios.Moneta.WebApi.Configuration;
using ArturRios.Moneta.WebApi.Documentation;
using ArturRios.Moneta.WebApi.Metrics;
using ArturRios.Moneta.WebApi.RateLimiting;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Util.WebApi.Configuration;
using ArturRios.Util.WebApi.Security.Interfaces;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Net.Http.Headers;
using Serilog;
using Serilog.Extensions.Logging;
using TokenAuthenticationOptions = ArturRios.Util.WebApi.Security.Configuration.AuthenticationOptions;

namespace ArturRios.Moneta.WebApi;

/// <summary>
///     Builds the server on Util.WebApi's standard sequence (IR-02): configuration, controllers, the invalid-model-state
///     envelope and Swagger (in the environments that allow it), then <see cref="ConfigureServices" />, then the
///     standard pipeline (forwarded headers, tracing, exceptions, Swagger, CORS, authentication) and the controllers.
///     Call <see cref="CreateApplication" />, not <c>Build</c>.
/// </summary>
public class Startup : WebApiStartup
{
    public const string CorsPolicyName = "MonetaWeb";

    private ServerSettings? _settings;

    public Startup(string[] args) : base(args, options => options.Swagger.ConfigureGenerator = SwaggerConfiguration.Configure)
    {
        // Serilog alone writes the log. The host's default providers (a plain-text console among them) are removed
        // rather than doubled; a provider registered on purpose, such as a test's recorder, still receives every event
        // Serilog lets through, after its level overrides.
        var providers = new LoggerProviderCollection();

        // First, so every later step has somewhere to log.
        LoggingConfiguration.Configure(providers);

        Builder.Logging.ClearProviders();
        Builder.Host.UseSerilog(providers: providers);

        Log.Information("Building the API in the {Environment} environment", Builder.Environment.EnvironmentName);
    }

    /// <summary>The settings the server was built with, once <see cref="CreateApplication" /> has run.</summary>
    public ServerSettings Settings => _settings ?? throw new InvalidOperationException("The server is not built yet.");

    /// <summary>Builds the server.</summary>
    /// <exception cref="InvalidConfigurationException">A setting is missing or wrong.</exception>
    public WebApplication CreateApplication()
    {
        var app = Build();

        // After the standard pipeline, which has no slot for it. It still sees the endpoint, since the application
        // routes ahead of every middleware it is given, and runs before the endpoint itself.
        app.UseRateLimiter();

        Log.Information("Ready to serve");

        return app;
    }

    protected override void ConfigureServices(WebApplicationBuilder builder)
    {
        var settings = ServerSettings.FromEnvironment();

        if (!settings.IsValid)
        {
            Log.Error("The configuration is invalid; the server will not start: {Problems}", settings.Problems);

            throw new InvalidConfigurationException(settings.Problems);
        }

        _settings = settings;

        // The version /swagger/v1/swagger.json is written in: the middleware's option, not the generator's. Harmless
        // where Util.WebApi serves no Swagger.
        builder.Services.ConfigureSwagger(SwaggerConfiguration.ConfigureEndpoint);

        var metrics = new MetricsOptions(settings.MetricsPort);

        builder.Services.AddSingleton(settings);
        builder.Services.AddSingleton<IStartupFilter>(new EdgePipeline(metrics));
        builder.Services.AddPostgreSqlProvider();
        builder.Services.AddDataConfigFromEnvironment<AppDbContext>(DatabaseSettings.Prefix);
        builder.Services.AddCommandHandlers();
        builder.Services.AddQueryHandlers();
        builder.Services.AddInfrastructure(settings);
        builder.Services.AddSingleton<InternalHealthEndpoint.Reports>();
        builder.Services.AddMonetaMetrics(metrics);
        builder.Services.AddMonetaRateLimiting(settings.RateLimits);

        AddAuthentication(builder.Services);
        AddForwardedHeaders(builder.Services, settings);
        AddCors(builder.Services, settings);

        Log.Information("Metrics are {Metrics}; the scheduler is {Scheduler}",
            metrics.Enabled ? $"served on port {metrics.Port}" : "off",
            settings.Scheduler.Enabled ? $"on, every {settings.Scheduler.Interval.TotalSeconds:F0} s" : "off");
    }

    /// <summary>
    ///     Every endpoint asks for a token unless it is marked anonymous (IR-03). Util.WebApi's
    ///     <c>AuthenticationMiddleware</c> tries each validator in turn, and each accepts its own token on its own surface
    ///     only: API keys on the App API, Heimdall's and customer sessions' tokens on the UI API. The webhooks' endpoints
    ///     are anonymous, and verify each notification themselves.
    /// </summary>
    private static void AddAuthentication(IServiceCollection services)
    {
        services.AddSingleton(new TokenAuthenticationOptions { EnableJwt = false });
        services.AddSingleton<ITokenValidator, ApiKeyValidator>();
        services.AddSingleton<ITokenValidator, HeimdallTokenValidator>();
        services.AddSingleton<ITokenValidator, CustomerSessionValidator>();
    }

    /// <summary>
    ///     Believes <c>X-Forwarded-For</c> and <c>X-Forwarded-Proto</c> from <c>MONETA_TRUSTED_PROXIES</c> only. Without
    ///     one, every caller is seen as the proxy's address, hence the warning.
    /// </summary>
    private static void AddForwardedHeaders(IServiceCollection services, ServerSettings settings)
    {
        if (settings.TrustedProxies.Count == 0 && settings.TrustedNetworks.Count == 0)
        {
            Log.Warning(
                "No trusted proxy is configured ({Variable}); behind a reverse proxy every caller will be rate " +
                "limited and logged under the proxy's address", ServerSettings.TrustedProxiesVariable);
        }

        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownProxies.Clear();
            options.KnownIPNetworks.Clear();

            foreach (var proxy in settings.TrustedProxies)
            {
                options.KnownProxies.Add(proxy);
            }

            foreach (var network in settings.TrustedNetworks)
            {
                options.KnownIPNetworks.Add(network);
            }
        });
    }

    /// <summary>
    ///     Lets <c>moneta-ui</c>'s origins (<c>MONETA_CORS_ORIGINS</c>) call the API from the browser. With none
    ///     configured no cross-origin request is allowed, rather than every one.
    /// </summary>
    private void AddCors(IServiceCollection services, ServerSettings settings)
    {
        if (settings.CorsOrigins.Count == 0)
        {
            Log.Warning("No web origin is configured ({Variable}); browsers will refuse every cross-origin request",
                ServerSettings.CorsOriginsVariable);

            return;
        }

        // Retry-After, so the web app can read how long a 429 asks it to wait.
        services.AddCors(cors => cors.AddPolicy(CorsPolicyName, policy => policy
            .WithOrigins([.. settings.CorsOrigins])
            .AllowAnyMethod()
            .AllowAnyHeader()
            .WithExposedHeaders(HeaderNames.RetryAfter)));

        Options.CorsPolicy = CorsPolicyName;
    }
}
