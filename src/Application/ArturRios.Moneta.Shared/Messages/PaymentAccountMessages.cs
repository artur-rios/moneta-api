using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

/// <summary>A seller's payment accounts (UC-08 to UC-10).</summary>
public static class PaymentAccountMessages
{
    public const string Retrieved = "Payment accounts retrieved.";
    public const string CompaniesRetrieved = "Payment companies retrieved.";
    public const string Connected = "Payment account connected.";
    public const string CredentialsReplaced = "Payment account credentials replaced.";
    public const string Removed = "Payment account removed.";

    /// <summary>UC-10 AF-02: no active account with this identifier in the seller; a removed one included.</summary>
    public const string AccountNotFound = "This payment account does not exist in this seller.";

    public const string CompanyRequired = "Company is required.";
    public const string CompanyUnknown = "Moneta cannot connect accounts at this company.";

    /// <summary>FR-PA-02: the Owner replaces the existing account's credentials instead (UC-10).</summary>
    public const string CompanyTaken =
        "This seller already has an account at this company. Replace its credentials instead.";

    /// <summary>AF-06, outside production.</summary>
    public const string LiveCredentialsOutsideProduction =
        "These are live credentials. Outside production, connect the company's sandbox or test account.";

    /// <summary>AF-06, in production.</summary>
    public const string SandboxCredentialsInProduction =
        "These are sandbox or test credentials. In production, connect the company's live account.";

    /// <summary>FR-PA-03.</summary>
    public const string CredentialsRejected = "The company rejected these credentials.";

    /// <summary>FR-PA-07: the account takes no card in BRL or USD, the first release's only method and currencies.</summary>
    public const string NothingToServe = "Moneta cannot take payments through this account: it takes no cards in BRL or USD.";

    public const string CompanyUnavailable = "The company could not be reached. Try again later.";

    /// <summary>AF-03: a credential the company asks for is missing; named by its label.</summary>
    public static string CredentialRequired(string label) => $"{label} is required.";
}

public static class PaymentAccountMessageMap
{
    /// <summary>A missing or malformed credential, named in its message, falls to the default 400.</summary>
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>(SellerAccessMessages.StatusCodes)
        {
            [PaymentAccountMessages.Retrieved] = HttpStatusCodes.Ok,
            [PaymentAccountMessages.CompaniesRetrieved] = HttpStatusCodes.Ok,
            [PaymentAccountMessages.Connected] = HttpStatusCodes.Created,
            [PaymentAccountMessages.CredentialsReplaced] = HttpStatusCodes.Ok,
            [PaymentAccountMessages.Removed] = HttpStatusCodes.Ok,
            [PaymentAccountMessages.AccountNotFound] = HttpStatusCodes.NotFound,
            [PaymentAccountMessages.CompanyRequired] = HttpStatusCodes.BadRequest,
            [PaymentAccountMessages.CompanyUnknown] = HttpStatusCodes.BadRequest,
            [PaymentAccountMessages.CompanyTaken] = HttpStatusCodes.Conflict,
            [PaymentAccountMessages.LiveCredentialsOutsideProduction] =
                HttpStatusCodes.UnprocessableEntity,
            [PaymentAccountMessages.SandboxCredentialsInProduction] =
                HttpStatusCodes.UnprocessableEntity,
            [PaymentAccountMessages.CredentialsRejected] = HttpStatusCodes.UnprocessableEntity,
            [PaymentAccountMessages.NothingToServe] = HttpStatusCodes.UnprocessableEntity,
            [PaymentAccountMessages.CompanyUnavailable] = HttpStatusCodes.ServiceUnavailable
        });
}

/// <summary>A seller's payment orders (UC-09).</summary>
public static class PaymentOrderMessages
{
    public const string Retrieved = "Payment orders retrieved.";
    public const string Saved = "Payment orders saved.";

    public const string OrdersRequired = "Give at least one payment order.";

    /// <summary>AF-03: an account was connected or removed between reading the orders and saving them.</summary>
    public const string Stale = "The payment accounts changed meanwhile. Read the orders again.";

    /// <summary>A method and currency the release keeps no order for, such as Pix or EUR.</summary>
    public static string OrderUnknown(PaymentMethodKind method, string currency) =>
        $"There is no {method} order in {currency}.";

    public static string OrderRepeated(PaymentMethodKind method, string currency) =>
        $"The {method} order in {currency} is given more than once.";

    public static string AccountRepeated(PaymentMethodKind method, string currency, string company) =>
        $"The {method} order in {currency} lists {company} more than once.";

    /// <summary>AF-03: an unknown or removed account.</summary>
    public static string AccountUnknown(PaymentMethodKind method, string currency, Guid id) =>
        $"The {method} order in {currency} lists {id}, which is not a connected payment account of this seller.";

    /// <summary>AF-02.</summary>
    public static string AccountCannotServe(PaymentMethodKind method, string currency, string company) =>
        $"{company} cannot take {method} payments in {currency}.";

    /// <summary>AF-03.</summary>
    public static string AccountLeftOut(PaymentMethodKind method, string currency, string company) =>
        $"The {method} order in {currency} leaves out {company}.";
}

public static class PaymentOrderMessageMap
{
    /// <summary>Every refusal of an order names it, and falls to the default 400 (AF-02, AF-03).</summary>
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>(SellerAccessMessages.StatusCodes)
        {
            [PaymentOrderMessages.Retrieved] = HttpStatusCodes.Ok,
            [PaymentOrderMessages.Saved] = HttpStatusCodes.Ok,
            [PaymentOrderMessages.OrdersRequired] = HttpStatusCodes.BadRequest,
            [PaymentOrderMessages.Stale] = HttpStatusCodes.BadRequest
        });
}
