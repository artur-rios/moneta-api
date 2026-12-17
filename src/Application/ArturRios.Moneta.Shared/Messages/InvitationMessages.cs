namespace ArturRios.Moneta.Shared.Messages;

/// <summary>
///     The invitation links' messages (UC-02, UC-05): reading an invitation and accepting it. An invitation that cannot
///     be used says why with <see cref="SellerInvitationMessages" />' own words.
/// </summary>
public static class InvitationMessages
{
    public const string Retrieved = "Invitation retrieved.";
    public const string SellerCreated = "Seller created.";
    public const string SellerJoined = "Seller joined.";

    public const string NotFound = "This invitation does not exist.";
    public const string OtherAddress = "This invitation was sent to another address.";
    public const string AlreadyMember = "You are already a member of this seller.";

    public const string NameRequired = "Name is required.";
    public const string NameTooLong = "Name must be at most 100 characters.";
    public const string CountryRequired = "Country is required.";
    public const string CountryUnknown = "Country must be an ISO 3166-1 alpha-2 code.";

    public const string HeimdallUnavailable = "Sign-in is unavailable right now. Try again later.";
}
