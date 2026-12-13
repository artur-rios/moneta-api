namespace ArturRios.Moneta.Shared.Messages;

/// <summary>A seller's members (FR-MB-03).</summary>
public static class MemberMessages
{
    public const string Retrieved = "Members retrieved.";
    public const string RoleChanged = "Member's role changed.";
    public const string Removed = "Member removed.";
    public const string Left = "You left the seller.";

    public const string RoleRequired = MemberInvitationMessages.RoleRequired;
    public const string RoleInvalid = MemberInvitationMessages.RoleInvalid;

    public const string NotFound = "Member not found.";
    public const string LastOwner = "The seller must keep an Owner: make another member an Owner first.";
}
