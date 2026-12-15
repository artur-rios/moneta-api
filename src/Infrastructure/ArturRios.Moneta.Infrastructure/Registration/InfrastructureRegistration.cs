using ArturRios.Billing.Stripe.Gateway;
using ArturRios.Jwt;
using ArturRios.Moneta.Infrastructure.Apps;
using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Customers;
using ArturRios.Moneta.Infrastructure.Data;
using ArturRios.Moneta.Infrastructure.Email;
using ArturRios.Moneta.Infrastructure.Health;
using ArturRios.Moneta.Infrastructure.Heimdall;
using ArturRios.Moneta.Infrastructure.Hermes;
using ArturRios.Moneta.Infrastructure.Http;
using ArturRios.Moneta.Infrastructure.Payments;
using ArturRios.Moneta.Infrastructure.RateLimiting;
using ArturRios.Moneta.Infrastructure.Retention;
using ArturRios.Moneta.Infrastructure.Scheduling;
using ArturRios.Moneta.Infrastructure.Secrets;
using ArturRios.Moneta.Infrastructure.Sellers;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Health;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.RateLimiting;
using ArturRios.Moneta.Shared.Scheduling;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Moneta.Shared.Sellers;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace ArturRios.Moneta.Infrastructure.Registration;

public static class InfrastructureRegistration
{
    /// <summary>Registers what the infrastructure provides, from settings already checked.</summary>
    public static IServiceCollection AddInfrastructure(this IServiceCollection services, ServerSettings settings)
    {
        services.TryAddSingleton(TimeProvider.System);

        services.AddSingleton(settings.Secrets);
        services.AddSingleton<AesGcmSecretProtector>();
        services.AddSingleton<ISecretProtector>(provider => provider.GetRequiredService<AesGcmSecretProtector>());
        services.AddScoped<SecretRotation>();

        services.AddSingleton(settings.OutboundHttp);
        services.AddSingleton(settings.Heimdall);
        services.AddSingleton(settings.Hermes);

        // One typed client per outside service (IR-06): bounded in time and size, no redirect followed, and none of
        // the factory's request logging, which would write each address and status beside the client's own lines.
        // Heimdall's calls also carry the caller key and the user's address (HeimdallCallerHeaders), and share one
        // application token.
        services.AddHttpContextAccessor();
        services.AddSingleton<HeimdallApplicationTokens>();
        services.AddTransient(provider => new HeimdallCallerHeaders(
            provider.GetRequiredService<IHttpContextAccessor>(), settings.Heimdall.CallerKey));
        services.AddHttpClient<IHeimdallClient, HeimdallClient>(client =>
            {
                client.BaseAddress = settings.Heimdall.BaseUrl;
                client.Timeout = settings.OutboundHttp.Timeout;
            })
            .ConfigurePrimaryHttpMessageHandler(() => OutboundHttp.CreateHandler(settings.OutboundHttp))
            .AddHttpMessageHandler<HeimdallCallerHeaders>()
            .RemoveAllLoggers();

        // Heimdall's signing keys, fetched by their own client: HeimdallJwks bounds the fetch and the key set itself.
        services.AddHttpClient(HeimdallJwks.HttpClientName)
            .ConfigurePrimaryHttpMessageHandler(() => OutboundHttp.CreateHandler(settings.OutboundHttp))
            .RemoveAllLoggers();
        services.AddSingleton(provider => new JwtHandler(provider.GetRequiredService<TimeProvider>()));
        services.AddSingleton<HeimdallJwks>();
        services.AddSingleton<IHeimdallTokenReader, HeimdallTokenReader>();
        services.AddSingleton(settings.CustomerSessions);

        // UC-37: customer sessions, opened once from a session link, held by Moneta's signed tokens.
        services.AddSingleton(new CustomerSessionLimits(settings.CustomerSessions.LinkLifetime,
            settings.CustomerSessions.IdleTimeout));
        services.AddSingleton<CustomerSessionTokens>();
        services.AddScoped<ICustomerSessions, CustomerSessions>();
        services.AddScoped<ICustomerSessionResolver, CustomerSessionResolver>();

        services.AddHttpClient<IHermesClient, HermesClient>(client =>
            {
                client.BaseAddress = settings.Hermes.BaseUrl;
                client.Timeout = settings.OutboundHttp.Timeout;
            })
            .ConfigurePrimaryHttpMessageHandler(() => OutboundHttp.CreateHandler(settings.OutboundHttp))
            .RemoveAllLoggers();

        // The emails Moneta sends: queued with what they report, tried at once, and again by the job (FR-EM-01).
        services.AddScoped<IEmailOutbox, EmailOutbox>();
        services.AddSingleton<BackgroundEmailSender>();
        services.AddSingleton<IEmailDispatcher>(provider => provider.GetRequiredService<BackgroundEmailSender>());
        services.AddHostedService(provider => provider.GetRequiredService<BackgroundEmailSender>());
        services.AddSingleton<IUiLinks>(new UiLinks(settings.PublicAddresses));
        services.AddScoped<IScheduledJob, SendQueuedEmailsJob>();

        services.AddScoped<ISellerInvitationAcceptance, SellerInvitationAcceptance>();
        services.AddScoped<IMemberInvitationAcceptance, MemberInvitationAcceptance>();
        services.AddScoped<IMembershipChanges, MembershipChanges>();

        // UC-13: the App API's keys.
        services.AddScoped<IApiKeyResolver, ApiKeyResolver>();

        // Events to apps (UC-15): recorded with their change, delivered by the job, signed, to public addresses only.
        services.AddScoped<IEventRecorder, EventRecorder>();
        services.AddHttpClient<WebhookSender>(client => client.Timeout = settings.OutboundHttp.Timeout)
            .ConfigurePrimaryHttpMessageHandler(() =>
            {
                var handler = OutboundHttp.CreateHandler(settings.OutboundHttp);
                handler.ConnectCallback = PublicAddresses.ConnectAsync;

                return handler;
            })
            .RemoveAllLoggers();
        services.AddScoped<IScheduledJob, DeliverWebhooksJob>();

        // UC-19 (FR-CK-02).
        services.AddScoped<IIdempotencyStore, IdempotencyStore>();
        services.AddScoped<IScheduledJob, PurgeIdempotencyRecordsJob>();

        // UC-42 (FR-CU-09, FR-CU-10).
        services.AddSingleton<RetentionSweeps>();
        services.AddScoped<IScheduledJob, DeleteExpiredRecordsJob>();

        // UC-20.
        services.AddScoped<ITransactions, Transactions>();
        services.AddScoped<IPaymentGateways, PaymentGateways>();

        services.AddSingleton(settings.RateLimits);
        services.AddSingleton<ITargetRateLimiter, TargetRateLimiter>();

        services.AddSingleton(settings.Scheduler);
        services.AddSingleton<SchedulerState>();
        services.AddSingleton<SchedulerPass>();
        services.AddHostedService<SchedulerService>();

        // The health checks, in the order the reports list them (§5.2).
        services.AddScoped<IServiceHealthCheck, DatabaseHealthCheck>();
        services.AddScoped<IServiceHealthCheck, SecretsHealthCheck>();
        services.AddScoped<IServiceHealthCheck, HeimdallHealthCheck>();
        services.AddScoped<IServiceHealthCheck, HermesHealthCheck>();
        services.AddScoped<IServiceHealthCheck, SchedulerHealthCheck>();

        // The payment companies (IR-05): one gateway package each, referenced and registered here alone, so adding or
        // dropping a company is this line and its package reference.
        services.AddStripePaymentGatewayFactory();
        services.AddSingleton<IPaymentGatewayCatalog, PaymentGatewayCatalog>();
        services.AddSingleton<IPaymentCredentialModes>(provider =>
            new PaymentCredentialModes(provider.GetRequiredService<IHostEnvironment>().IsProduction()));
        services.AddSingleton<IPaymentNotificationAddresses>(new PaymentNotificationAddresses(settings.PublicAddresses));
        services.AddScoped<IPaymentAccountConnections, PaymentAccountConnections>();
        services.AddScoped<IPaymentOrders, PaymentOrderReplacements>();
        services.AddScoped<IStoredSecretSet, PaymentAccountSecrets>();
        services.AddScoped<IStoredSecretSet, WebhookEndpointSecrets>();

        return services;
    }
}
