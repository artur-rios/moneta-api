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

    /// <summary>Turn manual Pix and invoices on or off: Owners (UC-11, UC-12, BR-05).</summary>
    ManageManualPixAndInvoices,

    /// <summary>Confirm or reject manual Pix payments: Owners and Admins (UC-24, BR-05).</summary>
    ConfirmManualPixPayments,

    /// <summary>Create, change and archive products, prices and coupons: Owners and Admins (UC-16 to UC-18, BR-05).</summary>
    ManageCatalogue,

    /// <summary>Create and delete integrations, their API keys and endpoints, and resend events: Owners and Admins (UC-13 to UC-15).</summary>
    ManageIntegrations,

    /// <summary>Leave the seller: every role, even while it is suspended (UC-06 AF-07).</summary>
    Leave,

    /// <summary>UC-28, UC-29: change and cancel subscriptions.</summary>
    ManageSubscriptions,

    /// <summary>UC-34: refund payments: Owners and Admins.</summary>
    RefundPayments,

    /// <summary>UC-40 step 4: export a customer's data, on their request: Owners and Admins (AF-04).</summary>
    ExportCustomers,

    /// <summary>UC-41: delete a customer's personal data, on their request: Owners and Admins (AF-01).</summary>
    EraseCustomers
}
