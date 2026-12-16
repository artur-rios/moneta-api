using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class ListMembersQueryHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<MemberInvitation, long> _invitations = new();
    private readonly Seller _seller;
    private readonly Guid _viewer = Guid.NewGuid();

    public ListMembersQueryHandlerTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        Add(Member.Create(_seller, _viewer, "Vera", "vera@example.com", MemberRole.Viewer, _clock.GetUtcNow()));
        Add(Member.Create(_seller, Guid.NewGuid(), "Olga", "olga@example.com", MemberRole.Owner,
            _clock.GetUtcNow().AddDays(-30)));
        var other = Seller.Create("Zeta", "BR", _clock.GetUtcNow());
        Add(Member.Create(other, Guid.NewGuid(), "Zed", "zed@example.com", MemberRole.Owner, _clock.GetUtcNow()));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private void Add(Member member) => _members.CreateAsync(member, Token).GetAwaiter().GetResult();

    private ListMembersQueryHandler Handler() => new(_members, _invitations, new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _clock);

    private async Task<MemberInvitation> InvitationAsync(string email, DateTimeOffset createdAt, Seller? seller = null)
    {
        var invitation = MemberInvitation.Create(seller ?? _seller, email, MemberRole.Admin, [1],
            HeimdallInvitationResult.Sent, Guid.NewGuid(), createdAt);
        await _invitations.CreateAsync(invitation, Token);

        return invitation;
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheMembersAreListed_ThenTheSellersMembersAndOpenInvitationsAreShown()
    {
        // Given
        var open = await InvitationAsync("ada@example.com", _clock.GetUtcNow().AddDays(-1));
        var revoked = await InvitationAsync("rev@example.com", _clock.GetUtcNow().AddDays(-1));
        revoked.Revoke(_clock.GetUtcNow());
        await InvitationAsync("old@example.com", _clock.GetUtcNow().AddDays(-8));
        await InvitationAsync("zed2@example.com", _clock.GetUtcNow(), Seller.Create("Zeta", "BR", _clock.GetUtcNow()));

        // When
        var result = await Handler().HandleAsync(
            new ListMembersQuery { SellerId = _seller.PublicId, IdentityId = _viewer }, Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([MemberMessages.Retrieved], result.Messages);
        Assert.Equal(["Olga", "Vera"], result.Data!.Members.Select(x => x.Name));
        var owner = result.Data.Members[0];
        Assert.Equal("olga@example.com", owner.Email);
        Assert.Equal(MemberRole.Owner, owner.Role);
        var invitation = Assert.Single(result.Data.Invitations);
        Assert.Equal(open.PublicId, invitation.Id);
        Assert.Equal("ada@example.com", invitation.Email);
        Assert.Equal(MemberRole.Admin, invitation.Role);
        Assert.Equal(open.ExpiresAt, invitation.ExpiresAt);
    }

    [UnitFact]
    public async Task GivenSomeoneWhoIsNotAMember_WhenTheMembersAreListed_ThenTheSellerIsAsIfItDidNotExist()
    {
        // When
        var result = await Handler().HandleAsync(
            new ListMembersQuery { SellerId = _seller.PublicId, IdentityId = Guid.NewGuid() }, Token);

        // Then
        Assert.Equal([SellerAccessMessages.NotFound], result.Errors);
        Assert.Null(result.Data);
    }
}
