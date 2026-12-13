using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

/// <summary>A seller's payment accounts (UC-08 to UC-10).</summary>
public static class PaymentAccountMessages
{
    public const string Retrieved = "Payment accounts retrieved.";
    public const string CompaniesRetrieved = "Payment companies retrieved.";
    public const string Connected = "Payment account connected.";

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
