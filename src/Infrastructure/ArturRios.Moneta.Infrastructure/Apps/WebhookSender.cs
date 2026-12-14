using System.Diagnostics;
using System.Text;
using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Secrets;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Infrastructure.Apps;

/// <summary>
///     Makes one attempt of a delivery (UC-15 steps 3 to 5): the event, signed under Standard Webhooks with the
///     integration's secret (FR-EV-07) and carrying its identifier (FR-EV-08), POSTed to the endpoint; the answer's status
///     and the time taken recorded (FR-EV-10). Never logs a body, a secret nor a signature (NFR-08).
/// </summary>
public sealed class WebhookSender(
    HttpClient http,
    ISecretProtector protector,
    TimeProvider clock,
    ILogger<WebhookSender> logger)
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public async Task SendAsync(WebhookDelivery delivery, CancellationToken cancellationToken)
    {
        var integration = delivery.Integration;

        // AF-04.
        if (integration.DeletedAt is not null || integration.Endpoint is null)
        {
            delivery.Stop(clock.GetUtcNow());
            logger.LogInformation("Webhook delivery {DeliveryId} stopped: its integration has no endpoint any more",
                delivery.PublicId);

            return;
        }

        string secret;

        try
        {
            secret = protector.Unprotect(integration.Endpoint.Secret);
        }
        catch (SecretUnreadableException)
        {
            delivery.Stop(clock.GetUtcNow());
            logger.LogError("Webhook delivery {DeliveryId} given up: integration {IntegrationId}'s signing secret " +
                            "cannot be decrypted with the configured keys", delivery.PublicId, integration.PublicId);

            return;
        }

        var recorded = delivery.Event;
        var id = recorded.PublicId.ToString();
        var body = Body(recorded);
        var timestamp = clock.GetUtcNow().ToUnixTimeSeconds();
        using var request = new HttpRequestMessage(HttpMethod.Post, integration.Endpoint.Url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        request.Headers.Add("webhook-id", id);
        request.Headers.Add("webhook-timestamp", timestamp.ToString());
        request.Headers.Add("webhook-signature", WebhookSignature.Sign(secret, id, timestamp, body));

        var watch = Stopwatch.StartNew();
        int? status = null;

        try
        {
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead,
                cancellationToken);
            status = (int)response.StatusCode;
        }
        catch (Exception exception) when (exception is HttpRequestException ||
                                          (exception is TaskCanceledException &&
                                           !cancellationToken.IsCancellationRequested))
        {
            // Unreachable, refused or too slow: no status (AF-01).
        }

        var elapsed = (int)Math.Min(watch.ElapsedMilliseconds, int.MaxValue);

        if (status is >= 200 and < 300)
        {
            delivery.Succeeded(clock.GetUtcNow(), status.Value, elapsed);
        }
        else
        {
            delivery.Failed(clock.GetUtcNow(), status, elapsed);
        }

        logger.LogInformation(
            "Webhook delivery {DeliveryId} of event {EventId} to integration {IntegrationId}, attempt {Attempt}: " +
            "{Status} in {DurationMs} ms, now {State}", delivery.PublicId, recorded.PublicId, integration.PublicId,
            delivery.Attempts, status?.ToString() ?? "no answer", elapsed, delivery.State);
    }

    /// <summary>The event itself, not an envelope (System Requirements Document §5.11).</summary>
    public static string Body(Event recorded)
    {
        using var data = JsonDocument.Parse(recorded.Payload);

        return JsonSerializer.Serialize(new
        {
            id = recorded.PublicId,
            type = recorded.Type,
            createdAt = recorded.CreatedAt,
            data = data.RootElement
        }, s_json);
    }
}
