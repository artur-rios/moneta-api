using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class SellerInvitationTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private static SellerInvitation Open() =>
        SellerInvitation.Create("ada@example.com", [1, 2, 3], HeimdallInvitationResult.Sent, Guid.NewGuid(), s_now);

    [UnitFact]
    public void GivenANewInvitation_WhenCreated_ThenItIsOpenForSevenDaysWithTheAddressLowercased()
    {
        // Given / When
        var invitation = SellerInvitation.Create("  Ada@Example.COM ", [9], HeimdallInvitationResult.AlreadyRegistered,
            Guid.NewGuid(), s_now);

        // Then
        Assert.Equal("ada@example.com", invitation.Email);
        Assert.Equal(InvitationState.Open, invitation.State);
        Assert.Equal(s_now.AddDays(7), invitation.ExpiresAt);
        Assert.Equal(s_now, invitation.CreatedAt);
        Assert.Equal(HeimdallInvitationResult.AlreadyRegistered, invitation.HeimdallResult);
        Assert.NotEqual(Guid.Empty, invitation.PublicId);
    }

    [UnitFact]
    public void GivenAnOpenInvitationPastItsExpiry_WhenItsStateIsRead_ThenItIsExpired()
    {
        // Given
        var invitation = Open();

        // When
        var state = invitation.StateAt(s_now.AddDays(7));

        // Then
        Assert.Equal(InvitationState.Expired, state);
        Assert.Equal(InvitationState.Open, invitation.StateAt(s_now.AddDays(7).AddTicks(-1)));
    }

    [UnitFact]
    public void GivenAnOpenInvitation_WhenRevoked_ThenItIsRevoked()
    {
        // Given
        var invitation = Open();

        // When
        var outcome = invitation.Revoke(s_now.AddHours(1));

        // Then
        Assert.Equal(InvitationState.Open, outcome);
        Assert.Equal(InvitationState.Revoked, invitation.State);
        Assert.Equal(InvitationState.Revoked, invitation.StateAt(s_now.AddHours(2)));
    }

    [UnitFact]
    public void GivenAnExpiredInvitation_WhenRevoked_ThenNothingChangesAndExpiredIsReported()
    {
        // Given
        var invitation = Open();

        // When
        var outcome = invitation.Revoke(s_now.AddDays(8));

        // Then
        Assert.Equal(InvitationState.Expired, outcome);
        Assert.Equal(InvitationState.Open, invitation.State);
    }

    [UnitFact]
    public void GivenARevokedInvitation_WhenRevokedAgain_ThenRevokedIsReported()
    {
        // Given
        var invitation = Open();
        invitation.Revoke(s_now);

        // When
        var outcome = invitation.Revoke(s_now.AddMinutes(1));

        // Then
        Assert.Equal(InvitationState.Revoked, outcome);
    }

    [UnitFact]
    public void GivenAnAcceptedInvitation_WhenRevoked_ThenAcceptedIsReported()
    {
        // Given
        var invitation = Open();
        invitation.Accept(s_now);

        // When
        var outcome = invitation.Revoke(s_now);

        // Then
        Assert.Equal(InvitationState.Accepted, outcome);
        Assert.Equal(InvitationState.Accepted, invitation.State);
    }

    [UnitFact]
    public void GivenAnOpenInvitationPastItsExpiry_WhenExpired_ThenExpiredIsWritten()
    {
        // Given
        var invitation = Open();

        // When
        invitation.Expire(s_now.AddDays(7));

        // Then
        Assert.Equal(InvitationState.Expired, invitation.State);
    }

    [UnitFact]
    public void GivenAnOpenInvitationStillValid_WhenExpired_ThenItStaysOpen()
    {
        // Given
        var invitation = Open();

        // When
        invitation.Expire(s_now.AddDays(6));

        // Then
        Assert.Equal(InvitationState.Open, invitation.State);
    }
}
