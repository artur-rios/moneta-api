namespace ArturRios.Moneta.Shared.Messages;

/// <summary>A seller's settings (UC-07).</summary>
public static class SellerSettingsMessages
{
    public const string Retrieved = "Settings retrieved.";
    public const string Saved = "Settings saved.";

    public const string NameRequired = InvitationMessages.NameRequired;
    public const string NameTooLong = InvitationMessages.NameTooLong;
    public const string CountryRequired = InvitationMessages.CountryRequired;
    public const string CountryUnknown = InvitationMessages.CountryUnknown;
    public const string TaxNumberInvalid = "Tax number must be a valid CNPJ or CPF.";
    public const string TaxNumberTooLong = "Tax number must be at most 32 characters.";
    public const string SuspensionDaysRequired = "Suspension period is required.";
    public const string SuspensionDaysOutOfRange = "Suspension period must be between 1 and 90 days.";
    public const string RetentionYearsRequired = "Retention period is required.";
    public const string RetentionYearsTooShort = "Retention period must be at least 5 years.";
    public const string RetentionYearsTooLong = "Retention period must be at most 100 years.";
    public const string CustomerCouponCodesRequired = "Whether customers may type coupon codes is required.";

    /// <summary>FR-ST-03: invoices are issued under the seller's tax number.</summary>
    public const string TaxNumberNeededForInvoices = "Turn invoices off before clearing the tax number.";
}
