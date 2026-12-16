using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class MemberInvitationTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private static readonly Seller s_seller = Seller.Create("Alpha", "BR", s_now.AddDays(-30));

    private static MemberInvitation Open(MemberRole role = MemberRole.Admin) =>
        MemberInvitation.Create(s_seller, "ada@example.com", role, [1, 2, 3], HeimdallInvitationResult.Sent,
            Guid.NewGuid(), s_now);

    [UnitFact]
    public void GivenAnAddressAndRole_WhenInvited_ThenTheInvitationIsOpenForSevenDaysToTheSellerInThatRole()
    {
        // Given
        var owner = Guid.NewGuid();

        // When
        var invitation = MemberInvitation.Create(s_seller, "  Ada@Example.COM ", MemberRole.Viewer, [9],
            HeimdallInvitationResult.AlreadyRegistered, owner, s_now);

        // Then
        Assert.Same(s_seller, invitation.Seller);
        Assert.Equal("ada@example.com", invitation.Email);
        Assert.Equal(MemberRole.Viewer, invitation.Role);
        Assert.Equal(InvitationState.Open, invitation.State);
        Assert.Equal(s_now, invitation.CreatedAt);
        Assert.Equal(s_now.AddDays(7), invitation.ExpiresAt);
        Assert.Equal(HeimdallInvitationResult.AlreadyRegistered, invitation.HeimdallResult);
        Assert.Equal(owner, invitation.InvitedBy);
        Assert.Equal([9], invitation.TokenHash);
        Assert.NotEqual(Guid.Empty, invitation.PublicId);
    }

    [UnitFact]
    public void GivenAnOpenInvitationPastItsExpiry_WhenItsStateIsRead_ThenItIsExpired()
    {
        // Given
        var invitation = Open();

        // When / Then
        Assert.Equal(InvitationState.Expired, invitation.StateAt(s_now.AddDays(7)));
        Assert.Equal(InvitationState.Open, invitation.StateAt(s_now.AddDays(7).AddTicks(-1)));
    }

    [UnitFact]
    public void GivenAnOpenInvitation_WhenRevoked_ThenItIsRevokedWhenItWas()
    {
        // Given
        var invitation = Open();

        // When
        var outcome = invitation.Revoke(s_now.AddHours(1));

        // Then
        Assert.Equal(InvitationState.Open, outcome);
        Assert.Equal(InvitationState.Revoked, invitation.State);
        Assert.Equal(s_now.AddHours(1), invitation.RevokedAt);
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
        Assert.Null(invitation.RevokedAt);
    }

    [UnitFact]
    public void GivenAnAcceptedInvitation_WhenRevoked_ThenNothingChangesAndAcceptedIsReported()
    {
        // Given
        var invitation = Open();
        invitation.Accept(s_now.AddHours(1));

        // When
        var outcome = invitation.Revoke(s_now.AddHours(2));

        // Then
        Assert.Equal(InvitationState.Accepted, outcome);
        Assert.Equal(InvitationState.Accepted, invitation.State);
    }

    [UnitFact]
    public void GivenAnOpenInvitationPastItsExpiry_WhenExpired_ThenItIsWrittenExpired()
    {
        // Given
        var invitation = Open();

        // When
        invitation.Expire(s_now.AddDays(1));
        var early = invitation.State;
        invitation.Expire(s_now.AddDays(7));

        // Then
        Assert.Equal(InvitationState.Open, early);
        Assert.Equal(InvitationState.Expired, invitation.State);
    }
}
