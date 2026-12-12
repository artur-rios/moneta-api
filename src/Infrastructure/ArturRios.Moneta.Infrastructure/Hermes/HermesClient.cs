using System.Net.Http.Headers;
using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Http;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Health;
using ArturRios.Moneta.Shared.Outbound;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Infrastructure.Hermes;

/// <summary>
///     <see cref="IHermesClient" /> over the <see cref="HttpClient" /> its registration configures. Messages go to
///     Hermes' one endpoint, <c>POST /api/emails</c>, with Moneta's API key as a bearer token.
/// </summary>
public sealed class HermesClient(
    HttpClient http,
    HermesSettings settings,
    OutboundHttpSettings bounds,
    ILogger<HermesClient> logger) : IHermesClient
{
    public const string EmailsPath = "api/emails";
    public const string HealthPath = "healthcheck";

    private readonly BoundedJsonSender _sender = new(http, bounds.MaxResponseBytes, "Hermes", logger);

    public async Task<EmailDelivery> SendEmailAsync(EmailMessage message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(message);

        // The status alone says what became of the message: an accepted one is never sent twice because its
        // answer could not be read.
        var result = await _sender.SendAsync<object>(HttpMethod.Post, EmailsPath,
            new { to = message.To, subject = message.Subject, body = message.Body, replyTo = message.ReplyTo },
            "e-mail send", cancellationToken,
            request => request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiKey),
            readBody: false);

        var outcome = result switch
        {
            { IsSuccessStatus: true } => EmailDeliveryOutcome.Accepted,
            { Failure: ServiceFailure.None, StatusCode: 429 } => EmailDeliveryOutcome.RetryLater,
            { Failure: ServiceFailure.None } => EmailDeliveryOutcome.Refused,
            _ => EmailDeliveryOutcome.RetryLater
        };

        if (outcome == EmailDeliveryOutcome.Refused)
        {
            logger.LogWarning("Hermes refused an e-mail: HTTP {StatusCode}", result.StatusCode);
        }

        return new EmailDelivery(outcome, result.StatusCode, result.RetryAfter);
    }

    public async Task<string> CheckReadinessAsync(CancellationToken cancellationToken)
    {
        var result = await _sender.SendAsync<object>(HttpMethod.Get, HealthPath, null, "health probe",
            cancellationToken, readBody: false);

        return result.IsSuccessStatus ? HealthStatuses.Healthy : HealthStatuses.Unhealthy;
    }
}
