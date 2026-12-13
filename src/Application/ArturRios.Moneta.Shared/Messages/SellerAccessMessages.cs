namespace ArturRios.Moneta.Shared.Messages;

/// <summary>Who may do what in a seller (System Requirements Document §7, FR-AU-05, FR-AU-06, FR-PL-14).</summary>
public static class SellerAccessMessages
{
    /// <summary>A seller the caller is not a member of is answered as if it did not exist.</summary>
    public const string NotFound = "This seller does not exist.";

    /// <summary>Someone removed from the seller, or who left it (FR-MB-10).</summary>
    public const string NoLongerMember = "You are no longer a member of this seller.";

    public const string RoleForbids = "Your role in this seller does not allow this.";

    public const string Suspended = "This seller is suspended: it can be read, not changed.";

    /// <summary>The statuses every seller-area message map includes.</summary>
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>
    {
        [NotFound] = 404,
        [NoLongerMember] = 403,
        [RoleForbids] = 403,
        [Suspended] = 403
    };
}
