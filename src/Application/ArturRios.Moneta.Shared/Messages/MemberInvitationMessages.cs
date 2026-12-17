namespace ArturRios.Moneta.Shared.Messages;

/// <summary>A seller's member invitations (UC-04, FR-MB-01 to FR-MB-04).</summary>
public static class MemberInvitationMessages
{
    public const string Created = "Member invitation sent.";
    public const string Revoked = "Member invitation revoked.";

    public const string EmailRequired = SellerInvitationMessages.EmailRequired;
    public const string EmailInvalid = SellerInvitationMessages.EmailInvalid;
    public const string RoleRequired = "Role is required.";
    public const string RoleInvalid = "Role must be Owner, Admin or Viewer.";

    public const string AlreadyMember = "This address is already a member of the seller.";
    public const string OpenInvitationExists = "This address already has an open invitation to the seller.";
    public const string NotFound = "Member invitation not found.";
    public const string AlreadyAccepted = SellerInvitationMessages.AlreadyAccepted;
    public const string AlreadyRevoked = SellerInvitationMessages.AlreadyRevoked;
    public const string AlreadyExpired = SellerInvitationMessages.AlreadyExpired;
}
