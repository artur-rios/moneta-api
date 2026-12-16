using System.Net;
using ArturRios.Moneta.Infrastructure.Hermes;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Health;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Hermes;

public class HermesClientTests
{
    private static readonly EmailMessage s_message =
        new("customer@example.test", "Your receipt", "Thank you for your payment.", "seller@example.test");

    private readonly RecordingLogger<HermesClient> _logger = new();

    private HermesClient Client(StubHandler handler) =>
        new(handler.Client("http://hermes.test/"), TestSettings.Read(TestSettings.Valid()).Hermes,
            TestSettings.Read(TestSettings.Valid()).OutboundHttp, _logger);

    [UnitFact]
    public async Task GivenAMessage_WhenSent_ThenItIsPostedWithMonetasKeyAndAccepted()
    {
        // Arrange
        var handler = StubHandler.Answering(HttpStatusCode.Accepted,
            """{"data":null,"messages":["The message was accepted for delivery."],"success":true}""");

        // Act
        var delivery = await Client(handler).SendEmailAsync(s_message, CancellationToken.None);

        // Assert
        Assert.Equal(EmailDeliveryOutcome.Accepted, delivery.Outcome);
        var request = Assert.Single(handler.Requests);
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Equal(new Uri("http://hermes.test/api/emails"), request.RequestUri);
        Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
        Assert.Equal(TestSettings.HermesApiKey, request.Headers.Authorization?.Parameter);
        Assert.Equal(
            """{"to":"customer@example.test","subject":"Your receipt","body":"Thank you for your payment.","replyTo":"seller@example.test"}""",
            handler.Bodies[0]);
    }

    [UnitTheory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task GivenALimitOrAFailureAtHermes_WhenSent_ThenItIsToBeRetried(HttpStatusCode status)
    {
        // Act
        var delivery = await Client(StubHandler.Answering(status)).SendEmailAsync(s_message, CancellationToken.None);

        // Assert
        Assert.Equal(EmailDeliveryOutcome.RetryLater, delivery.Outcome);
    }

    [UnitFact]
    public async Task GivenHermesUnreachable_WhenSent_ThenItIsToBeRetried()
    {
        // Act
        var delivery = await Client(StubHandler.Throwing(new HttpRequestException()))
            .SendEmailAsync(s_message, CancellationToken.None);

        // Assert
        Assert.Equal(EmailDeliveryOutcome.RetryLater, delivery.Outcome);
    }

    [UnitTheory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task GivenARefusal_WhenSent_ThenItIsRefusedWithoutLoggingTheMessage(HttpStatusCode status)
    {
        // Act
        var delivery = await Client(StubHandler.Answering(status)).SendEmailAsync(s_message, CancellationToken.None);

        // Assert
        Assert.Equal(EmailDeliveryOutcome.Refused, delivery.Outcome);
        Assert.Equal((int)status, delivery.StatusCode);
        Assert.DoesNotContain("customer@example.test", _logger.All);
        Assert.DoesNotContain("Thank you", _logger.All);
        Assert.DoesNotContain(TestSettings.HermesApiKey, _logger.All);
    }

    [UnitTheory]
    [InlineData(HttpStatusCode.OK, HealthStatuses.Healthy)]
    [InlineData(HttpStatusCode.ServiceUnavailable, HealthStatuses.Unhealthy)]
    public async Task GivenHermesHealthAnswer_WhenChecked_ThenItIsReadAsAHealthStatus(HttpStatusCode status,
        string expected)
    {
        // Arrange
        var handler = StubHandler.Answering(status);

        // Act
        var health = await Client(handler).CheckReadinessAsync(CancellationToken.None);

        // Assert
        Assert.Equal(expected, health);
        Assert.Equal(new Uri("http://hermes.test/healthcheck"), handler.Requests[0].RequestUri);
        Assert.Null(handler.Requests[0].Headers.Authorization);
    }
}
