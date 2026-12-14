using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class ResendEventCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly AsyncFakeRepository<Event, long> _events = new();
    private readonly AsyncFakeRepository<WebhookDelivery, long> _deliveries = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;

    public ResendEventCommandHandlerTests() => _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ResendEventCommandHandler Handler() => new(
        new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _integrations, _events,
        _deliveries, _clock);

    private async Task MemberAsync(MemberRole role = MemberRole.Admin) =>
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role,
            _clock.GetUtcNow()), Token);

    private async Task<Integration> IntegrationAsync(bool endpoint = true, Seller? seller = null)
    {
        var integration = Integration.Create(seller ?? _seller, "Heimdall", _person, _clock.GetUtcNow());

        if (endpoint)
        {
            integration.SetEndpoint("https://app.example.com", "stored", 1, _person, _clock.GetUtcNow());
        }

        await _integrations.CreateAsync(integration, Token);

        return integration;
    }

    private async Task<Event> EventAsync(Seller? seller = null)
    {
        var recorded = Event.Record(seller ?? _seller, EventTypes.CheckoutPaid, new { }, _clock.GetUtcNow());
        await _events.CreateAsync(recorded, Token);

        return recorded;
    }

    private ResendEventCommand Resend(Guid integrationId, Guid eventId) => new()
    {
        SellerId = _seller.PublicId,
        IntegrationId = integrationId,
        EventId = eventId,
        ActingIdentityId = _person
    };

    [UnitTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    public async Task GivenADeliveredEvent_WhenAnOwnerOrAdminResendsIt_ThenANewDeliveryIsDueAtOnce(MemberRole role)
    {
        // Given
        await MemberAsync(role);
        var integration = await IntegrationAsync();
        var recorded = await EventAsync();
        var first = WebhookDelivery.Queue(recorded, integration, _clock.GetUtcNow().AddHours(-1));
        first.Succeeded(_clock.GetUtcNow().AddHours(-1), 200, 10);
        await _deliveries.CreateAsync(first, Token);

        // When
        var result = await Handler().HandleAsync(Resend(integration.PublicId, recorded.PublicId), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([DeliveryMessages.Queued], result.Messages);
        var queued = Assert.Single(_deliveries.Query(), x => x.State == WebhookDeliveryState.Pending);
        Assert.Equal((recorded, integration, _clock.GetUtcNow()), (queued.Event, queued.Integration, queued.NextAttemptAt));
        Assert.Equal(queued.PublicId, result.Data!.Delivery!.Id);
    }

    [UnitFact]
    public async Task GivenAPendingDeliveryOfTheEvent_WhenItIsResent_ThenNoSecondOneIsQueued()
    {
        // Given
        await MemberAsync();
        var integration = await IntegrationAsync();
        var recorded = await EventAsync();
        var pending = WebhookDelivery.Queue(recorded, integration, _clock.GetUtcNow());
        await _deliveries.CreateAsync(pending, Token);

        // When
        var result = await Handler().HandleAsync(Resend(integration.PublicId, recorded.PublicId), Token);

        // Then
        Assert.Equal([DeliveryMessages.Queued], result.Messages);
        Assert.Single(_deliveries.Query());
        Assert.Equal(pending.PublicId, result.Data!.Delivery!.Id);
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyResendAnEvent_ThenItIsRefused()
    {
        // Given (AF-05)
        await MemberAsync(MemberRole.Viewer);
        var integration = await IntegrationAsync();
        var recorded = await EventAsync();

        // When
        var result = await Handler().HandleAsync(Resend(integration.PublicId, recorded.PublicId), Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], result.Errors);
        Assert.Empty(_deliveries.Query());
    }

    [UnitFact]
    public async Task GivenAnotherSellersEventOrIntegration_WhenItIsResent_ThenItIsNotFound()
    {
        // Given (AF-06)
        await MemberAsync();
        var beta = Seller.Create("Beta", "BR", _clock.GetUtcNow());
        var integration = await IntegrationAsync();
        var foreignIntegration = await IntegrationAsync(seller: beta);
        var recorded = await EventAsync();
        var foreignEvent = await EventAsync(beta);

        // When
        var otherEvent = await Handler().HandleAsync(Resend(integration.PublicId, foreignEvent.PublicId), Token);
        var otherIntegration = await Handler().HandleAsync(Resend(foreignIntegration.PublicId, recorded.PublicId),
            Token);

        // Then
        Assert.Equal([DeliveryMessages.EventNotFound], otherEvent.Errors);
        Assert.Equal([IntegrationMessages.NotFound], otherIntegration.Errors);
        Assert.Empty(_deliveries.Query());
    }

    [UnitFact]
    public async Task GivenAnIntegrationWithoutEndpoint_WhenAnEventIsResent_ThenThereIsNoEndpoint()
    {
        // Given
        await MemberAsync();
        var integration = await IntegrationAsync(endpoint: false);
        var recorded = await EventAsync();

        // When
        var result = await Handler().HandleAsync(Resend(integration.PublicId, recorded.PublicId), Token);

        // Then
        Assert.Equal([WebhookEndpointMessages.NotSet], result.Errors);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenAnAdminResendsAnEvent_ThenItIsRefused()
    {
        // Given
        await MemberAsync();
        var integration = await IntegrationAsync();
        var recorded = await EventAsync();
        _seller.State = SellerState.Suspended;

        // When
        var result = await Handler().HandleAsync(Resend(integration.PublicId, recorded.PublicId), Token);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], result.Errors);
    }
}
