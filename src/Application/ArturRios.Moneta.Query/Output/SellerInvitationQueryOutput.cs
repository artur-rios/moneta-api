using ArturRios.Mediator.Query;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Query.Output;

/// <summary>A seller invitation in the platform admin's list.</summary>
public class SellerInvitationQueryOutput : QueryOutput
{
    public Guid Id { get; init; }

    public string Email { get; init; } = string.Empty;

    /// <summary>Open, Accepted, Revoked or Expired, as of the request.</summary>
    public InvitationState State { get; init; }

    public HeimdallInvitationResult HeimdallResult { get; init; }

    /// <summary>Moneta's invitation email: Pending while not yet sent (UC-01 AF-07), Sent, or GivenUp.</summary>
    public OutgoingEmailState? EmailState { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? AcceptedAt { get; init; }

    public DateTimeOffset? RevokedAt { get; init; }
}
