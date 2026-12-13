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

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private GetInvitationQueryHandler Handler() => new(_invitations, _clock);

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
}
