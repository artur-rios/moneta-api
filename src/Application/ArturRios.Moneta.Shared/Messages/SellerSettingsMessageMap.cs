using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

public static class SellerSettingsMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>(SellerAccessMessages.StatusCodes)
        {
            [SellerSettingsMessages.Retrieved] = HttpStatusCodes.Ok,
            [SellerSettingsMessages.Saved] = HttpStatusCodes.Ok,
            [SellerSettingsMessages.NameRequired] = HttpStatusCodes.BadRequest,
            [SellerSettingsMessages.NameTooLong] = HttpStatusCodes.BadRequest,
            [SellerSettingsMessages.CountryRequired] = HttpStatusCodes.BadRequest,
            [SellerSettingsMessages.CountryUnknown] = HttpStatusCodes.BadRequest,
            [SellerSettingsMessages.TaxNumberInvalid] = HttpStatusCodes.BadRequest,
            [SellerSettingsMessages.TaxNumberTooLong] = HttpStatusCodes.BadRequest,
            [SellerSettingsMessages.SuspensionDaysRequired] = HttpStatusCodes.BadRequest,
            [SellerSettingsMessages.SuspensionDaysOutOfRange] = HttpStatusCodes.BadRequest,
            [SellerSettingsMessages.RetentionYearsRequired] = HttpStatusCodes.BadRequest,
            [SellerSettingsMessages.RetentionYearsTooShort] = HttpStatusCodes.BadRequest,
            [SellerSettingsMessages.RetentionYearsTooLong] = HttpStatusCodes.BadRequest,
            [SellerSettingsMessages.CustomerCouponCodesRequired] = HttpStatusCodes.BadRequest,
            [SellerSettingsMessages.TaxNumberNeededForInvoices] = HttpStatusCodes.Conflict
        });
}
