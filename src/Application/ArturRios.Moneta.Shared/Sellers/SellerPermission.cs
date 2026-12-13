namespace ArturRios.Moneta.Shared.Sellers;

/// <summary>What a member asks to do in a seller, as the rows of System Requirements Document §7 name it.</summary>
public enum SellerPermission
{
    /// <summary>Read anything in the seller but secrets: every role.</summary>
    Read,

    /// <summary>Invite, change and remove members: Owners.</summary>
    ManageMembers,

    /// <summary>Change the seller's settings: Owners and Admins (UC-07).</summary>
    ManageSettings,

    /// <summary>Connect, order, replace and remove payment accounts: Owners (UC-08 to UC-10, BR-05).</summary>
    ManagePaymentAccounts,

    /// <summary>Create, change and archive products, prices and coupons: Owners and Admins (UC-16 to UC-18, BR-05).</summary>
    ManageCatalogue,

    /// <summary>Leave the seller: every role, even while it is suspended (UC-06 AF-07).</summary>
    Leave
}
