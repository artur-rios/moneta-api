using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Shared.Tests.Sellers;

public class SellerAccessTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<FormerMember, long> _formerMembers = new();
    private readonly Guid _person = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private async Task<Seller> MemberAsync(MemberRole role, SellerState state = SellerState.Active)
    {
        var seller = Seller.Create("Alpha", "BR", s_now);
        seller.State = state;
        await _members.CreateAsync(Member.Create(seller, _person, "Ada", "ada@example.com", role, s_now), Token);

        return seller;
    }

    private Task<SellerAccessResult> CheckAsync(Guid seller, SellerPermission permission) =>
        new SellerAccess(_members, _formerMembers).CheckAsync(seller, _person, permission, Token);

    [UnitTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    [InlineData(MemberRole.Viewer)]
    public async Task GivenAnyMember_WhenTheyRead_ThenTheyMay(MemberRole role)
    {
        // Given
        var seller = await MemberAsync(role);

        // When
        var result = await CheckAsync(seller.PublicId, SellerPermission.Read);

        // Then
        Assert.True(result.Allowed);
        Assert.Equal(role, result.Member!.Role);
        Assert.Same(seller, result.Member.Seller);
    }

    [UnitFact]
    public async Task GivenAMemberOfASuspendedSeller_WhenTheyRead_ThenTheyMay()
    {
        // Given
        var seller = await MemberAsync(MemberRole.Viewer, SellerState.Suspended);

        // When / Then
        Assert.True((await CheckAsync(seller.PublicId, SellerPermission.Read)).Allowed);
    }

    [UnitTheory]
    [InlineData(MemberRole.Owner, true)]
    [InlineData(MemberRole.Admin, false)]
    [InlineData(MemberRole.Viewer, false)]
    public async Task GivenARole_WhenMembersAreManaged_ThenOnlyAnOwnerMay(MemberRole role, bool allowed)
    {
        // Given
        var seller = await MemberAsync(role);

        // When
        var result = await CheckAsync(seller.PublicId, SellerPermission.ManageMembers);

        // Then
        Assert.Equal(allowed, result.Allowed);
        Assert.Equal(allowed ? [] : [SellerAccessMessages.RoleForbids], result.Errors);
    }

    [UnitTheory]
    [InlineData(MemberRole.Owner, true)]
    [InlineData(MemberRole.Admin, false)]
    [InlineData(MemberRole.Viewer, false)]
    public async Task GivenARole_WhenManualPixOrInvoicesAreTurnedOnOrOff_ThenOnlyAnOwnerMay(MemberRole role,
        bool allowed)
    {
        // Given
        var seller = await MemberAsync(role);

        // When
        var result = await CheckAsync(seller.PublicId, SellerPermission.ManageManualPixAndInvoices);

        // Then
        Assert.Equal(allowed, result.Allowed);
        Assert.Equal(allowed ? [] : [SellerAccessMessages.RoleForbids], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnOwnerOfASuspendedSeller_WhenManualPixIsTurnedOnOrOff_ThenTheSellerIsReadOnly()
    {
        // Given
        var seller = await MemberAsync(MemberRole.Owner, SellerState.Suspended);

        // When
        var result = await CheckAsync(seller.PublicId, SellerPermission.ManageManualPixAndInvoices);

        // Then
        Assert.False(result.Allowed);
        Assert.Equal([SellerAccessMessages.Suspended], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnOwnerOfASuspendedSeller_WhenMembersAreManaged_ThenTheSellerIsReadOnly()
    {
        // Given
        var seller = await MemberAsync(MemberRole.Owner, SellerState.Suspended);

        // When
        var result = await CheckAsync(seller.PublicId, SellerPermission.ManageMembers);

        // Then
        Assert.False(result.Allowed);
        Assert.Equal([SellerAccessMessages.Suspended], result.Errors);
    }

    [UnitFact]
    public async Task GivenSomeoneElsesSeller_WhenChecked_ThenItIsAsIfItDidNotExist()
    {
        // Given
        await MemberAsync(MemberRole.Owner);
        var other = Seller.Create("Zeta", "BR", s_now);
        await _members.CreateAsync(
            Member.Create(other, Guid.NewGuid(), null, "zed@example.com", MemberRole.Owner, s_now), Token);

        // When
        var result = await CheckAsync(other.PublicId, SellerPermission.Read);

        // Then
        Assert.False(result.Allowed);
        Assert.Null(result.Member);
        Assert.Equal([SellerAccessMessages.NotFound], result.Errors);
    }

    [UnitFact]
    public async Task GivenSomeoneRemovedFromTheSeller_WhenTheyMakeAnyRequest_ThenTheyAreToldTheyAreNoLongerAMember()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        await _formerMembers.CreateAsync(FormerMember.Create(seller, _person, s_now), Token);

        // When
        var result = await CheckAsync(seller.PublicId, SellerPermission.Read);

        // Then
        Assert.False(result.Allowed);
        Assert.Equal([SellerAccessMessages.NoLongerMember], result.Errors);
        Assert.Equal(403, SellerAccessMessages.StatusCodes[SellerAccessMessages.NoLongerMember]);
    }

    [UnitTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    [InlineData(MemberRole.Viewer)]
    public async Task GivenAnyMemberOfASuspendedSeller_WhenTheyLeave_ThenTheyMay(MemberRole role)
    {
        // Given
        var seller = await MemberAsync(role, SellerState.Suspended);

        // When
        var result = await CheckAsync(seller.PublicId, SellerPermission.Leave);

        // Then
        Assert.True(result.Allowed);
        Assert.Equal(role, result.Member!.Role);
    }
}
