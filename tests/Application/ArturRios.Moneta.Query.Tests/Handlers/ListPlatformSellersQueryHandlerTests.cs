using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Validation;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class ListPlatformSellersQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Seller, long> _sellers = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ListPlatformSellersQueryHandler Handler() => new(_sellers, new ListPlatformSellersQueryValidator());

    private async Task<Seller> StoredAsync(string name, int members, SellerState state = SellerState.Active)
    {
        var seller = Seller.Create(name, "BR", s_now.AddDays(-members));
        seller.State = state;
        for (var i = 0; i < members; i++)
        {
            Member.Create(seller, Guid.NewGuid(), null, $"m{i}@example.com", MemberRole.Owner, s_now);
        }

        await _sellers.CreateAsync(seller, Token);

        return seller;
    }

    [UnitFact]
    public async Task GivenSellers_WhenThePlatformAdminListsThem_ThenEachShowsItsStateCreationAndMemberCountByName()
    {
        // Given
        var zeta = await StoredAsync("Zeta", 1, SellerState.Suspended);
        await StoredAsync("Alpha", 3);

        // When
        var result = await Handler().HandleAsync(new ListPlatformSellersQuery { PageNumber = 1, PageSize = 20 }, Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([PlatformSellerMessages.Retrieved], result.Messages);
        Assert.Equal(["Alpha", "Zeta"], result.Data!.Select(x => x.Name));
        Assert.Equal(3, result.Data![0].Members);
        var last = result.Data![1];
        Assert.Equal(zeta.PublicId, last.Id);
        Assert.Equal("BR", last.Country);
        Assert.Equal(SellerState.Suspended, last.State);
        Assert.Equal(zeta.CreatedAt, last.CreatedAt);
        Assert.Equal(1, last.Members);
    }

    [UnitFact]
    public async Task GivenAState_WhenListed_ThenOnlySellersInItAreListed()
    {
        // Given
        await StoredAsync("Alpha", 1);
        await StoredAsync("Zeta", 1, SellerState.Suspended);

        // When
        var result = await Handler().HandleAsync(
            new ListPlatformSellersQuery { PageNumber = 1, PageSize = 20, State = "suspended" }, Token);

        // Then
        Assert.Equal(["Zeta"], result.Data!.Select(x => x.Name));
    }

    [UnitFact]
    public async Task GivenAnUnknownState_WhenListed_ThenItIsRefused()
    {
        // When
        var result = await Handler().HandleAsync(
            new ListPlatformSellersQuery { PageNumber = 1, PageSize = 20, State = "Closed" }, Token);

        // Then
        Assert.Equal([PlatformSellerMessages.InvalidState], result.Errors);
    }
}
