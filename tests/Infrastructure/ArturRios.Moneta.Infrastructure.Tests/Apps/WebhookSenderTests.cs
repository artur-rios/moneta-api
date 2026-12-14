using System.Net;
using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Infrastructure.Apps;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Util.Test.Attributes;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Infrastructure.Tests.Apps;

public class WebhookSenderTests
{
    private const string Secret = "whsec_MfKQ9r8GKYqrTwjUPD8ILPZIo2LaLaSw";
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly Seller _seller;

    public WebhookSenderTests() => _seller = Seller.Create("Shop", "BR", _clock.GetUtcNow());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private WebhookDelivery Delivery(Action<Integration>? change = null)
    {
        var integration = Integration.Create(_seller, "Heimdall", Guid.NewGuid(), _clock.GetUtcNow());
        integration.SetEndpoint("https://app.example.com/moneta", "enc:" + Secret, 1, Guid.NewGuid(),
            _clock.GetUtcNow());
        change?.Invoke(integration);
        var recorded = Event.Record(_seller, EventTypes.CheckoutPaid, new { id = "c-1", amount = 1000 },
            _clock.GetUtcNow().AddMinutes(-1));

        return WebhookDelivery.Queue(recorded, integration, _clock.GetUtcNow());
    }

    private WebhookSender Sender(StubHandler handler, ISecretProtector? protector = null) =>
        new(handler.Client(), protector ?? new FakeProtector(), _clock, NullLogger<WebhookSender>.Instance);

    [UnitFact]
    public async Task GivenADueDelivery_WhenTheEndpointAnswers2xx_ThenItWasSentSignedWithTheEventAndIsDelivered()
    {
        // Given
        var handler = StubHandler.Answering(HttpStatusCode.NoContent);
        var delivery = Delivery();

        // When
        await Sender(handler).SendAsync(delivery, Token);

        // Then
        var request = Assert.Single(handler.Requests);
        Assert.Equal((HttpMethod.Post, "https://app.example.com/moneta"),
            (request.Method, request.RequestUri!.ToString()));
        var id = delivery.Event.PublicId.ToString();
        var timestamp = _clock.GetUtcNow().ToUnixTimeSeconds();
        var body = handler.Bodies.Single();
        Assert.Equal(id, request.Headers.GetValues("webhook-id").Single());
        Assert.Equal(timestamp.ToString(), request.Headers.GetValues("webhook-timestamp").Single());
        Assert.Equal(WebhookSignature.Sign(Secret, id, timestamp, body),
            request.Headers.GetValues("webhook-signature").Single());
        Assert.Equal("application/json", request.Content!.Headers.ContentType!.MediaType);
        var sent = JsonDocument.Parse(body).RootElement;
        Assert.Equal((id, EventTypes.CheckoutPaid, "c-1", 1000),
            (sent.GetProperty("id").GetString(), sent.GetProperty("type").GetString(),
                sent.GetProperty("data").GetProperty("id").GetString(),
                sent.GetProperty("data").GetProperty("amount").GetInt32()));
        Assert.Equal(delivery.Event.CreatedAt, sent.GetProperty("createdAt").GetDateTimeOffset());
        Assert.Equal((WebhookDeliveryState.Delivered, 204), (delivery.State, delivery.LastStatusCode));
    }

    [UnitFact]
    public async Task GivenADueDelivery_WhenTheEndpointAnswers500_ThenItIsRetriedLater()
    {
        // Given (AF-01)
        var delivery = Delivery();

        // When
        await Sender(StubHandler.Answering(HttpStatusCode.InternalServerError)).SendAsync(delivery, Token);

        // Then
        Assert.Equal((WebhookDeliveryState.Pending, 500, _clock.GetUtcNow() + WebhookDelivery.RetryDelays[0]),
            (delivery.State, delivery.LastStatusCode, delivery.NextAttemptAt));
    }

    [UnitFact]
    public async Task GivenADueDelivery_WhenTheEndpointRedirects_ThenItIsNotFollowedAndRetried()
    {
        // Given
        var delivery = Delivery();

        // When
        await Sender(StubHandler.Answering(HttpStatusCode.Found)).SendAsync(delivery, Token);

        // Then
        Assert.Equal((WebhookDeliveryState.Pending, 302), (delivery.State, delivery.LastStatusCode));
    }

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenAnUnreachableOrSlowEndpoint_WhenItIsSent_ThenItIsRetriedWithoutAStatus(bool timeout)
    {
        // Given (AF-01)
        var delivery = Delivery();
        Exception failure = timeout ? new TaskCanceledException("timed out") : new HttpRequestException("refused");

        // When
        await Sender(StubHandler.Throwing(failure)).SendAsync(delivery, Token);

        // Then
        Assert.Equal((WebhookDeliveryState.Pending, 1, (int?)null),
            (delivery.State, delivery.Attempts, delivery.LastStatusCode));
    }

    [UnitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GivenADeletedIntegrationOrARemovedEndpoint_WhenItIsDue_ThenItIsGivenUpWithoutSending(
        bool deleted)
    {
        // Given (AF-04)
        var handler = StubHandler.Answering(HttpStatusCode.OK);
        var delivery = Delivery(integration =>
        {
            if (deleted)
            {
                integration.Delete(Guid.NewGuid(), _clock.GetUtcNow());
            }
            else
            {
                integration.RemoveEndpoint(Guid.NewGuid(), _clock.GetUtcNow());
            }
        });

        // When
        await Sender(handler).SendAsync(delivery, Token);

        // Then
        Assert.Empty(handler.Requests);
        Assert.Equal((WebhookDeliveryState.GivenUp, 0), (delivery.State, delivery.Attempts));
    }

    [UnitFact]
    public async Task GivenASecretTheKeysCannotRead_WhenItIsDue_ThenItIsGivenUpWithoutSending()
    {
        // Given
        var handler = StubHandler.Answering(HttpStatusCode.OK);
        var delivery = Delivery();

        // When
        await Sender(handler, new UnreadableProtector()).SendAsync(delivery, Token);

        // Then
        Assert.Empty(handler.Requests);
        Assert.Equal(WebhookDeliveryState.GivenUp, delivery.State);
    }

    private sealed class FakeProtector : ISecretProtector
    {
        public int CurrentVersion => 1;

        public string Protect(string secret) => "enc:" + secret;

        public string Unprotect(string stored) => stored["enc:".Length..];

        public bool IsCurrent(string stored) => true;
    }

    private sealed class UnreadableProtector : ISecretProtector
    {
        public int CurrentVersion => 2;

        public string Protect(string secret) => secret;

        public string Unprotect(string stored) => throw new SecretUnreadableException("its key is gone");

        public bool IsCurrent(string stored) => false;
    }
}
