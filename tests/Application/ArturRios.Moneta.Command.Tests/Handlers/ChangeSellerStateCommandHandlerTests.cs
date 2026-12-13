using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class ChangeSellerStateCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Seller, long> _sellers = new();
    private readonly Guid _admin = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ChangeSellerStateCommandHandler Handler() => new(_sellers, _clock);

    private async Task<Seller> StoredAsync(SellerState state = SellerState.Active)
    {
        var seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        seller.State = state;
        await _sellers.CreateAsync(seller, Token);

        return seller;
    }

    private ChangeSellerStateCommand Command(Guid seller, SellerState to) =>
        new() { SellerId = seller, State = to, ActingIdentityId = _admin };

    [UnitFact]
    public async Task GivenAnActiveSeller_WhenSuspended_ThenItIsSuspendedAndTheAdminsChangeIsInItsHistory()
    {
        // Given
        var seller = await StoredAsync();

        // When
        var result = await Handler().HandleAsync(Command(seller.PublicId, SellerState.Suspended), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([PlatformSellerMessages.Suspended], result.Messages);
        Assert.Equal(seller.PublicId, result.Data!.Id);
        Assert.Equal(SellerState.Suspended, result.Data.State);
        var stored = (await _sellers.GetByIdAsync(seller.Id, Token)).Data!;
        Assert.Equal(SellerState.Suspended, stored.State);
        var entry = Assert.Single(stored.Changes);
        Assert.Equal(_admin, entry.Actor);
        Assert.Equal(_clock.GetUtcNow(), entry.At);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenReactivated_ThenItIsActive()
    {
        // Given
        var seller = await StoredAsync(SellerState.Suspended);

        // When
        var result = await Handler().HandleAsync(Command(seller.PublicId, SellerState.Active), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([PlatformSellerMessages.Reactivated], result.Messages);
        Assert.Equal(SellerState.Active, result.Data!.State);
        Assert.Single(seller.Changes);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenSuspendedAgain_ThenItSaysSoAndNothingIsRecorded()
    {
        // Given
        var seller = await StoredAsync(SellerState.Suspended);

        // When
        var result = await Handler().HandleAsync(Command(seller.PublicId, SellerState.Suspended), Token);

        // Then
        Assert.Equal([PlatformSellerMessages.AlreadySuspended], result.Errors);
        Assert.Empty(seller.Changes);
    }

    [UnitFact]
    public async Task GivenAnActiveSeller_WhenReactivated_ThenItSaysSoAndNothingIsRecorded()
    {
        // Given
        var seller = await StoredAsync();

        // When
        var result = await Handler().HandleAsync(Command(seller.PublicId, SellerState.Active), Token);

        // Then
        Assert.Equal([PlatformSellerMessages.AlreadyActive], result.Errors);
        Assert.Empty(seller.Changes);
    }

    [UnitFact]
    public async Task GivenNoSuchSeller_WhenSuspended_ThenItIsNotFound()
    {
        // When
        var result = await Handler().HandleAsync(Command(Guid.NewGuid(), SellerState.Suspended), Token);

        // Then
        Assert.Equal([PlatformSellerMessages.NotFound], result.Errors);
    }
}
