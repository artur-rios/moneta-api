using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Command.Output;

/// <summary>A seller invitation as the platform admin sees it, after it was sent or revoked.</summary>
public class SellerInvitationCommandOutput : CommandOutput
{
    public Guid Id { get; init; }

    public string Email { get; init; } = string.Empty;

    /// <summary>Open, Accepted, Revoked or Expired.</summary>
    public InvitationState State { get; init; }

    /// <summary>Whether Heimdall sent a registration invitation, or found the address already registered.</summary>
    public HeimdallInvitationResult HeimdallResult { get; init; }

    /// <summary>Moneta's own invitation email: Pending while not yet sent (UC-01 AF-07), Sent, or GivenUp.</summary>
    public OutgoingEmailState? EmailState { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public static SellerInvitationCommandOutput From(SellerInvitation invitation, DateTimeOffset now) => new()
    {
        Id = invitation.PublicId,
        Email = invitation.Email,
        State = invitation.StateAt(now),
        HeimdallResult = invitation.HeimdallResult,
        EmailState = invitation.OutgoingEmail?.State,
        CreatedAt = invitation.CreatedAt,
        ExpiresAt = invitation.ExpiresAt
    };
}
