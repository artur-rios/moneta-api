using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class ListMySellersQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly Guid _person = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task MemberOfAsync(string seller, Guid identity, MemberRole role, SellerState state = SellerState.Active)
    {
        var created = Seller.Create(seller, "BR", s_now);
        created.State = state;
        await _members.CreateAsync(Member.Create(created, identity, "Ada", "ada@example.com", role, s_now), Token);
    }

    [UnitFact]
    public async Task GivenAPersonInSeveralSellers_WhenTheirSellersAreListed_ThenEachComesWithTheirRoleByName()
    {
        // Given
        await MemberOfAsync("Zeta", _person, MemberRole.Viewer, SellerState.Suspended);
        await MemberOfAsync("Alpha", _person, MemberRole.Owner);
        await MemberOfAsync("Someone else's", Guid.NewGuid(), MemberRole.Owner);

        // When
        var result = await new ListMySellersQueryHandler(_members).HandleAsync(
            new ListMySellersQuery { IdentityId = _person }, Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([SellerMessages.MembershipsRetrieved], result.Messages);
        Assert.Collection(result.Data!.Sellers,
            alpha =>
            {
                Assert.Equal("Alpha", alpha.Name);
                Assert.Equal(MemberRole.Owner, alpha.Role);
                Assert.Equal(SellerState.Active, alpha.State);
                Assert.Equal("BR", alpha.Country);
            },
            zeta =>
            {
                Assert.Equal("Zeta", zeta.Name);
                Assert.Equal(MemberRole.Viewer, zeta.Role);
                Assert.Equal(SellerState.Suspended, zeta.State);
            });
    }

    [UnitFact]
    public async Task GivenAPersonInNoSeller_WhenTheirSellersAreListed_ThenTheListIsEmpty()
    {
        // When
        var result = await new ListMySellersQueryHandler(_members).HandleAsync(
            new ListMySellersQuery { IdentityId = _person }, Token);

        // Then
        Assert.True(result.Success);
        Assert.Empty(result.Data!.Sellers);
    }
}
