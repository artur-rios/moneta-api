using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Command.Output;

/// <summary>A member invitation as its seller's Owners see it, after it was sent or revoked.</summary>
public class MemberInvitationCommandOutput : CommandOutput
{
    public Guid Id { get; init; }

    public string Email { get; init; } = string.Empty;

    public MemberRole Role { get; init; }

    /// <summary>Open, Accepted, Revoked or Expired.</summary>
    public InvitationState State { get; init; }

    /// <summary>Whether Heimdall sent a registration invitation, or found the address already registered.</summary>
    public HeimdallInvitationResult HeimdallResult { get; init; }

    /// <summary>Moneta's own invitation email: Pending while not yet sent (UC-04 AF-06), Sent, or GivenUp.</summary>
    public OutgoingEmailState? EmailState { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public static MemberInvitationCommandOutput From(MemberInvitation invitation, DateTimeOffset now) => new()
    {
        Id = invitation.PublicId,
        Email = invitation.Email,
        Role = invitation.Role,
        State = invitation.StateAt(now),
        HeimdallResult = invitation.HeimdallResult,
        EmailState = invitation.OutgoingEmail?.State,
        CreatedAt = invitation.CreatedAt,
        ExpiresAt = invitation.ExpiresAt
    };
}
