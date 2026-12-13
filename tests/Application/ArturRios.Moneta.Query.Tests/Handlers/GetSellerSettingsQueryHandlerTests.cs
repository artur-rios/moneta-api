using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class GetSellerSettingsQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly Guid _person = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private GetSellerSettingsQueryHandler Handler() =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()));

    [UnitTheory]
    [InlineData(MemberRole.Viewer, SellerState.Active)]
    [InlineData(MemberRole.Owner, SellerState.Suspended)]
    public async Task GivenAnyMember_WhenTheyReadTheSettings_ThenTheyGetThemAll(MemberRole role, SellerState state)
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        seller.ChangeSettings(new SellerSettings("Alpha", "BR", "11222333000181", 45, 6, true), Guid.NewGuid(), s_now);
        seller.InvoicesOn = true;
        seller.State = state;
        await _members.CreateAsync(Member.Create(seller, _person, "Ada", "ada@example.com", role, s_now), Token);

        // When
        var result = await Handler().HandleAsync(new GetSellerSettingsQuery
        {
            SellerId = seller.PublicId,
            IdentityId = _person
        }, Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([SellerSettingsMessages.Retrieved], result.Messages);
        Assert.Equal("Alpha", result.Data!.Name);
        Assert.Equal("BR", result.Data.Country);
        Assert.Equal("11222333000181", result.Data.TaxNumber);
        Assert.Equal(45, result.Data.SuspensionDays);
        Assert.Equal(6, result.Data.RetentionYears);
        Assert.True(result.Data.CustomerCouponCodes);
        Assert.True(result.Data.InvoicesOn);
    }

    [UnitFact]
    public async Task GivenSomeoneNotAMember_WhenTheyReadTheSettings_ThenTheSellerIsAsIfItDidNotExist()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        await _members.CreateAsync(Member.Create(seller, Guid.NewGuid(), "Olga", "olga@example.com", MemberRole.Owner,
            s_now), Token);

        // When
        var result = await Handler().HandleAsync(new GetSellerSettingsQuery
        {
            SellerId = seller.PublicId,
            IdentityId = _person
        }, Token);

        // Then
        Assert.Equal([SellerAccessMessages.NotFound], result.Errors);
    }
}
