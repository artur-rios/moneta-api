using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Messages;

/// <summary>UC-01's messages: inviting a seller, listing and revoking the invitations.</summary>
public static class SellerInvitationMessages
{
    public const string Created = "Seller invitation sent.";
    public const string Retrieved = "Seller invitations retrieved.";
    public const string Revoked = "Seller invitation revoked.";

    public const string EmailRequired = "Email is required.";
    public const string EmailInvalid = "Email is not a valid address.";
    public const string InvalidState = "State must be Open, Accepted, Revoked or Expired.";

    public const string OpenInvitationExists = "This address already has an open seller invitation.";
    public const string NotFound = "Seller invitation not found.";
    public const string AlreadyAccepted = "This invitation was already used.";
    public const string AlreadyRevoked = "This invitation was already revoked.";
    public const string AlreadyExpired = "This invitation has already expired.";

    public const string HeimdallUnavailable = "Heimdall is unavailable, so the invitation was not sent. Try again later.";
    public const string HeimdallRefused =
        "Heimdall refused the invitation: allow Moneta's application to send registration invitations in Heimdall, " +
        "and keep Moneta's scope invite-only.";

    /// <summary>Why an invitation in <paramref name="state" /> cannot be used, or null when it can (FR-PL-08).</summary>
    public static string? UnusableBecause(InvitationState state) => state switch
    {
        InvitationState.Accepted => AlreadyAccepted,
        InvitationState.Revoked => AlreadyRevoked,
        InvitationState.Expired => AlreadyExpired,
        _ => null
    };
}
