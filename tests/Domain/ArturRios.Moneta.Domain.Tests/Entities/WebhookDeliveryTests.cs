using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class WebhookDeliveryTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now);

    private Integration WithEndpoint(string name = "Heimdall")
    {
        var integration = Integration.Create(_seller, name, Guid.NewGuid(), s_now);
        integration.SetEndpoint("https://app.example.com", "stored", 1, Guid.NewGuid(), s_now);

        return integration;
    }

    [UnitFact]
    public void GivenData_WhenAnEventIsRecorded_ThenItKeepsItsTypeTimeAndDataAsJson()
    {
        // When
        var recorded = Event.Record(_seller, EventTypes.CheckoutPaid, new { id = "c-1", amount = 1000 }, s_now);

        // Then
        Assert.NotEqual(Guid.Empty, recorded.PublicId);
        Assert.Equal((EventTypes.CheckoutPaid, s_now), (recorded.Type, recorded.CreatedAt));
        var data = JsonDocument.Parse(recorded.Payload).RootElement;
        Assert.Equal(("c-1", 1000), (data.GetProperty("id").GetString(), data.GetProperty("amount").GetInt32()));
    }

    [UnitFact]
    public void GivenAnEvent_WhenItIsQueuedForAnIntegration_ThenTheDeliveryIsPendingAndDueAtOnce()
    {
        // Given
        var recorded = Event.Record(_seller, EventTypes.CheckoutPaid, new { }, s_now);

        // When
        var delivery = WebhookDelivery.Queue(recorded, WithEndpoint(), s_now);

        // Then
        Assert.Equal((WebhookDeliveryState.Pending, 0, s_now, s_now),
            (delivery.State, delivery.Attempts, delivery.NextAttemptAt, delivery.CreatedAt));
        Assert.Null(delivery.LastAttemptAt);
    }

    [UnitFact]
    public void GivenAPendingDelivery_WhenTheEndpointAnswers2xx_ThenItIsDeliveredWithTheAttemptRecorded()
    {
        // Given
        var delivery = WebhookDelivery.Queue(Event.Record(_seller, EventTypes.CheckoutPaid, new { }, s_now),
            WithEndpoint(), s_now);

        // When
        delivery.Succeeded(s_now.AddSeconds(5), 204, 120);

        // Then
        Assert.Equal((WebhookDeliveryState.Delivered, 1, 204, 120, s_now.AddSeconds(5)),
            (delivery.State, delivery.Attempts, delivery.LastStatusCode, delivery.LastDurationMs,
                delivery.LastAttemptAt));
    }

    [UnitFact]
    public void GivenAnEndpointThatKeepsFailing_WhenEachAttemptFails_ThenRetriesGrowAndItIsGivenUpWithinThreeDays()
    {
        // Given (AF-01)
        var delivery = WebhookDelivery.Queue(Event.Record(_seller, EventTypes.CheckoutPaid, new { }, s_now),
            WithEndpoint(), s_now);
        var at = s_now;
        var gaps = new List<TimeSpan>();

        // When
        while (delivery.State == WebhookDeliveryState.Pending)
        {
            delivery.Failed(at, 500, 30);

            if (delivery.State == WebhookDeliveryState.Pending)
            {
                gaps.Add(delivery.NextAttemptAt - at);
                at = delivery.NextAttemptAt;
            }
        }

        // Then
        Assert.Equal(WebhookDeliveryState.GivenUp, delivery.State);
        Assert.Equal(WebhookDelivery.RetryDelays.Count + 1, delivery.Attempts);
        Assert.Equal(WebhookDelivery.RetryDelays, gaps);
        Assert.All(gaps.Zip(gaps.Skip(1)), pair => Assert.True(pair.Second >= pair.First));
        Assert.True(at - s_now <= TimeSpan.FromDays(3));
        Assert.Equal((500, 30), (delivery.LastStatusCode, delivery.LastDurationMs));
    }

    [UnitFact]
    public void GivenAnEndpointThatDoesNotAnswer_WhenTheAttemptFails_ThenNoStatusIsRecorded()
    {
        // Given
        var delivery = WebhookDelivery.Queue(Event.Record(_seller, EventTypes.CheckoutPaid, new { }, s_now),
            WithEndpoint(), s_now);

        // When
        delivery.Failed(s_now, null, 10_000);

        // Then
        Assert.Equal((WebhookDeliveryState.Pending, (int?)null, s_now + WebhookDelivery.RetryDelays[0]),
            (delivery.State, delivery.LastStatusCode, delivery.NextAttemptAt));
    }

    [UnitFact]
    public void GivenAPendingDelivery_WhenItIsStopped_ThenItIsGivenUpWithoutAnAttempt()
    {
        // Given (AF-04)
        var delivery = WebhookDelivery.Queue(Event.Record(_seller, EventTypes.CheckoutPaid, new { }, s_now),
            WithEndpoint(), s_now);

        // When
        delivery.Stop(s_now);

        // Then
        Assert.Equal((WebhookDeliveryState.GivenUp, 0), (delivery.State, delivery.Attempts));
    }

    [UnitFact]
    public void GivenAnEventType_WhenItIsChecked_ThenOnlyTheCatalogueTypesAreKnown()
    {
        Assert.Contains(EventTypes.SubscriptionRenewed, EventTypes.All);
        Assert.Equal(21, EventTypes.All.Count);
        Assert.Equal(EventTypes.All.Count, EventTypes.All.Distinct().Count());
    }

    [UnitFact]
    public void GivenAPendingDelivery_WhenItIsLeased_ThenItIsHeldBackUntilTheLeaseEnds()
    {
        // Given
        var delivery = WebhookDelivery.Queue(Event.Record(_seller, EventTypes.CheckoutPaid, new { }, s_now),
            WithEndpoint(), s_now);

        // When
        delivery.Lease(s_now.AddMinutes(2));

        // Then
        Assert.Equal((WebhookDeliveryState.Pending, s_now.AddMinutes(2)), (delivery.State, delivery.NextAttemptAt));
    }
}
