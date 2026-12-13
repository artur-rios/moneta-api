namespace ArturRios.Moneta.Shared.Messages;

/// <summary>Platform → Sellers (UC-03, FR-PL-10, FR-PL-11).</summary>
public static class PlatformSellerMessages
{
    public const string Retrieved = "Sellers retrieved.";
    public const string Suspended = "Seller suspended.";
    public const string Reactivated = "Seller reactivated.";
    public const string NotFound = "This seller does not exist.";
    public const string AlreadySuspended = "This seller is already suspended.";
    public const string AlreadyActive = "This seller is already active.";
    public const string InvalidState = "State must be Active or Suspended.";
}
