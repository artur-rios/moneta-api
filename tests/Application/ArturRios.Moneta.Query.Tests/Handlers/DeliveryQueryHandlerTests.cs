using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class DeliveryQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly AsyncFakeRepository<WebhookDelivery, long> _deliveries = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Alpha", "BR", s_now);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ListDeliveriesQueryHandler Handler() =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _integrations, _deliveries);

    private async Task<Integration> IntegrationAsync(Seller? seller = null)
    {
        var integration = Integration.Create(seller ?? _seller, "Heimdall", _person, s_now);
        integration.SetEndpoint("https://app.example.com", "stored", 1, _person, s_now);
        await _integrations.CreateAsync(integration, Token);

        return integration;
    }

    private async Task<WebhookDelivery> DeliveryAsync(Integration integration, DateTimeOffset at, string type)
    {
        var delivery = WebhookDelivery.Queue(Event.Record(integration.Seller, type, new { }, at), integration, at);
        await _deliveries.CreateAsync(delivery, Token);

        return delivery;
    }

    private ListDeliveriesQuery Query(Guid integrationId) =>
        new() { SellerId = _seller.PublicId, IntegrationId = integrationId, IdentityId = _person };

    [UnitFact]
    public async Task GivenAViewer_WhenTheyListAnIntegrationsDeliveries_ThenTheyGetItsOwnNewestFirst()
    {
        // Given
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", MemberRole.Viewer,
            s_now), Token);
        var integration = await IntegrationAsync();
        var other = await IntegrationAsync();
        var older = await DeliveryAsync(integration, s_now, EventTypes.CheckoutPaid);
        var newer = await DeliveryAsync(integration, s_now.AddMinutes(5), EventTypes.SubscriptionCreated);
        newer.Failed(s_now.AddMinutes(5), 503, 40);
        await DeliveryAsync(other, s_now, EventTypes.CheckoutPaid);

        // When
        var result = await Handler().HandleAsync(Query(integration.PublicId), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([DeliveryMessages.Retrieved], result.Messages);
        var listed = result.Data!.Deliveries;
        Assert.Equal([newer.PublicId, older.PublicId], listed.Select(x => x.Id));
        var first = listed[0];
        Assert.Equal((newer.Event.PublicId, EventTypes.SubscriptionCreated, "Pending", 1, 503, 40),
            (first.EventId, first.EventType, first.State, first.Attempts, first.LastStatusCode, first.LastDurationMs));
        Assert.Equal(newer.NextAttemptAt, first.NextAttemptAt);
    }

    [UnitFact]
    public async Task GivenManyDeliveries_WhenTheyAreListed_ThenOnlyTheLatestHundredCome()
    {
        // Given
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", MemberRole.Admin,
            s_now), Token);
        var integration = await IntegrationAsync();

        for (var i = 0; i < ListDeliveriesQueryHandler.Limit + 5; i++)
        {
            await DeliveryAsync(integration, s_now.AddSeconds(i), EventTypes.CheckoutPaid);
        }

        // When
        var result = await Handler().HandleAsync(Query(integration.PublicId), Token);

        // Then
        Assert.Equal(ListDeliveriesQueryHandler.Limit, result.Data!.Deliveries.Count);
        Assert.Equal(s_now.AddSeconds(ListDeliveriesQueryHandler.Limit + 4), result.Data.Deliveries[0].CreatedAt);
    }

    [UnitFact]
    public async Task GivenAnotherSellersOrADeletedIntegration_WhenItsDeliveriesAreListed_ThenItIsNotFound()
    {
        // Given (AF-06)
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", MemberRole.Admin,
            s_now), Token);
        var foreign = await IntegrationAsync(Seller.Create("Beta", "BR", s_now));
        var deleted = await IntegrationAsync();
        deleted.Delete(_person, s_now);

        // When
        var other = await Handler().HandleAsync(Query(foreign.PublicId), Token);
        var gone = await Handler().HandleAsync(Query(deleted.PublicId), Token);

        // Then
        Assert.Equal([IntegrationMessages.NotFound], other.Errors);
        Assert.Equal([IntegrationMessages.NotFound], gone.Errors);
    }

    [UnitFact]
    public async Task GivenSomeoneNotAMember_WhenTheyListDeliveries_ThenTheSellerIsNotFound()
    {
        // Given
        var integration = await IntegrationAsync();

        // When
        var result = await Handler().HandleAsync(Query(integration.PublicId), Token);

        // Then
        Assert.Equal([SellerAccessMessages.NotFound], result.Errors);
    }
}
