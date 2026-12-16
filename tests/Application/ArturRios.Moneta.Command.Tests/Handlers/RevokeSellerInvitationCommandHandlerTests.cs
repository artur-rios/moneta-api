using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class RevokeSellerInvitationCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<SellerInvitation, long> _invitations = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private RevokeSellerInvitationCommandHandler Handler() => new(_invitations, _clock);

    private async Task<SellerInvitation> StoredAsync(DateTimeOffset createdAt)
    {
        var invitation = SellerInvitation.Create("ada@example.com", [1, 2, 3], HeimdallInvitationResult.Sent,
            Guid.NewGuid(), createdAt);
        await _invitations.CreateAsync(invitation, Token);

        return invitation;
    }

    [UnitFact]
    public async Task GivenAnOpenInvitation_WhenRevoked_ThenItIsRevoked()
    {
        // Given
        var invitation = await StoredAsync(_clock.GetUtcNow().AddDays(-1));

        // When
        var result = await Handler().HandleAsync(new RevokeSellerInvitationCommand { InvitationId = invitation.PublicId },
            Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([SellerInvitationMessages.Revoked], result.Messages);
        Assert.Equal(InvitationState.Revoked, result.Data!.State);
        Assert.Equal(InvitationState.Revoked, (await _invitations.GetByIdAsync(invitation.Id, Token)).Data!.State);
    }

    [UnitFact]
    public async Task GivenNoSuchInvitation_WhenRevoked_ThenItIsNotFound()
    {
        // When
        var result = await Handler().HandleAsync(new RevokeSellerInvitationCommand { InvitationId = Guid.NewGuid() },
            Token);

        // Then
        Assert.Equal([SellerInvitationMessages.NotFound], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnExpiredInvitation_WhenRevoked_ThenItSaysExpiredAndNothingChanges()
    {
        // Given
        var invitation = await StoredAsync(_clock.GetUtcNow().AddDays(-8));

        // When
        var result = await Handler().HandleAsync(new RevokeSellerInvitationCommand { InvitationId = invitation.PublicId },
            Token);

        // Then
        Assert.Equal([SellerInvitationMessages.AlreadyExpired], result.Errors);
        Assert.Equal(InvitationState.Open, invitation.State);
    }

    [UnitFact]
    public async Task GivenARevokedInvitation_WhenRevoked_ThenItSaysRevoked()
    {
        // Given
        var invitation = await StoredAsync(_clock.GetUtcNow().AddDays(-1));
        invitation.Revoke(_clock.GetUtcNow());

        // When
        var result = await Handler().HandleAsync(new RevokeSellerInvitationCommand { InvitationId = invitation.PublicId },
            Token);

        // Then
        Assert.Equal([SellerInvitationMessages.AlreadyRevoked], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnAcceptedInvitation_WhenRevoked_ThenItSaysUsed()
    {
        // Given
        var invitation = await StoredAsync(_clock.GetUtcNow().AddDays(-1));
        invitation.Accept(_clock.GetUtcNow());

        // When
        var result = await Handler().HandleAsync(new RevokeSellerInvitationCommand { InvitationId = invitation.PublicId },
            Token);

        // Then
        Assert.Equal([SellerInvitationMessages.AlreadyAccepted], result.Errors);
    }
}
