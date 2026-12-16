using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class InvitationQueryHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<SellerInvitation, long> _invitations = new();
    private readonly AsyncFakeRepository<MemberInvitation, long> _memberInvitations = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private GetInvitationQueryHandler Handler() => new(_invitations, _memberInvitations, _clock);

    private async Task<(string Token, SellerInvitation Invitation)> StoredAsync(DateTimeOffset createdAt)
    {
        var token = InvitationTokens.New();
        var invitation = SellerInvitation.Create("ada@example.com", InvitationTokens.Hash(token),
            HeimdallInvitationResult.Sent, Guid.NewGuid(), createdAt);
        await _invitations.CreateAsync(invitation, Token);

        return (token, invitation);
    }

    [UnitFact]
    public async Task GivenAnOpenSellerInvitation_WhenItsLinkIsRead_ThenItSaysItInvitesToCreateASeller()
    {
        // Given
        var (token, invitation) = await StoredAsync(_clock.GetUtcNow().AddDays(-1));

        // When
        var result = await Handler().HandleAsync(new GetInvitationQuery { Token = token }, Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([InvitationMessages.Retrieved], result.Messages);
        Assert.Equal(InvitationKind.Seller, result.Data!.Kind);
        Assert.Equal("ada@example.com", result.Data.Email);
        Assert.Equal(invitation.ExpiresAt, result.Data.ExpiresAt);
    }

    [UnitTheory]
    [InlineData("well-formed-but-unknown")]
    [InlineData("not/a/token")]
    public async Task GivenATokenNoInvitationHas_WhenRead_ThenItIsNotFound(string token)
    {
        // Given
        await StoredAsync(_clock.GetUtcNow());

        // When
        var result = await Handler().HandleAsync(new GetInvitationQuery { Token = token }, Token);

        // Then
        Assert.Equal([InvitationMessages.NotFound], result.Errors);
    }

    [UnitTheory]
    [InlineData(InvitationState.Accepted, SellerInvitationMessages.AlreadyAccepted)]
    [InlineData(InvitationState.Revoked, SellerInvitationMessages.AlreadyRevoked)]
    [InlineData(InvitationState.Expired, SellerInvitationMessages.AlreadyExpired)]
    public async Task GivenAnInvitationNoLongerOpen_WhenRead_ThenItSaysWhich(InvitationState state, string error)
    {
        // Given
        var (token, invitation) = await StoredAsync(_clock.GetUtcNow().AddDays(state == InvitationState.Expired ? -8 : -1));
        if (state == InvitationState.Accepted)
        {
            invitation.Accept(_clock.GetUtcNow());
        }
        else if (state == InvitationState.Revoked)
        {
            invitation.Revoke(_clock.GetUtcNow());
        }

        // When
        var result = await Handler().HandleAsync(new GetInvitationQuery { Token = token }, Token);

        // Then
        Assert.Equal([error], result.Errors);
    }

    private async Task<(string Token, MemberInvitation Invitation)> MemberInvitedAsync(DateTimeOffset createdAt)
    {
        var token = InvitationTokens.New();
        var seller = Seller.Create("Olga's Shop", "BR", createdAt.AddDays(-30));
        var invitation = MemberInvitation.Create(seller, "ada@example.com", MemberRole.Viewer,
            InvitationTokens.Hash(token), HeimdallInvitationResult.Sent, Guid.NewGuid(), createdAt);
        await _memberInvitations.CreateAsync(invitation, Token);

        return (token, invitation);
    }

    [UnitFact]
    public async Task GivenAnOpenMemberInvitation_WhenItsLinkIsRead_ThenItNamesTheSellerAndTheRoleOffered()
    {
        // Given
        await StoredAsync(_clock.GetUtcNow());
        var (token, invitation) = await MemberInvitedAsync(_clock.GetUtcNow().AddDays(-1));

        // When
        var result = await Handler().HandleAsync(new GetInvitationQuery { Token = token }, Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([InvitationMessages.Retrieved], result.Messages);
        Assert.Equal(InvitationKind.Member, result.Data!.Kind);
        Assert.Equal("ada@example.com", result.Data.Email);
        Assert.Equal("Olga's Shop", result.Data.SellerName);
        Assert.Equal(MemberRole.Viewer, result.Data.Role);
        Assert.Equal(invitation.ExpiresAt, result.Data.ExpiresAt);
    }

    [UnitFact]
    public async Task GivenAnExpiredMemberInvitation_WhenItsLinkIsRead_ThenItSaysItExpired()
    {
        // Given
        var (token, _) = await MemberInvitedAsync(_clock.GetUtcNow().AddDays(-8));

        // When
        var result = await Handler().HandleAsync(new GetInvitationQuery { Token = token }, Token);

        // Then
        Assert.False(result.Success);
        Assert.Equal([MemberInvitationMessages.AlreadyExpired], result.Errors);
    }

    [UnitFact]
    public async Task GivenASellerInvitation_WhenItsLinkIsRead_ThenItCarriesNoSellerNorRole()
    {
        // Given
        var (token, _) = await StoredAsync(_clock.GetUtcNow());

        // When
        var result = await Handler().HandleAsync(new GetInvitationQuery { Token = token }, Token);

        // Then
        Assert.Null(result.Data!.SellerName);
        Assert.Null(result.Data.Role);
    }
}
