namespace ArturRios.Moneta.Shared.Messages;

/// <summary>UC-40, App API: the app creates, finds and reads its seller's customers.</summary>
public static class AppCustomerMessages
{
    /// <summary>Step 1.</summary>
    public const string Created = "The customer was created.";

    /// <summary>Step 3, by public identifier.</summary>
    public const string Retrieved = "The customer was retrieved.";

    /// <summary>Step 3, by reference or email.</summary>
    public const string Found = "The customers were found.";

    /// <summary>AF-03: no customer of the key's seller has that identifier (FR-AU-07).</summary>
    public const string NotFound = "No customer of this seller has that identifier.";

    /// <summary>AF-01 (FR-CU-01).</summary>
    public const string EmailTaken = "A customer of this seller already has this email.";

    /// <summary>AF-02.</summary>
    public const string EmailInvalid = "The email is required and must be a valid address of at most 254 characters.";

    /// <summary>AF-02.</summary>
    public const string NameInvalid = "The name is required, at most 200 characters.";

    /// <summary>AF-02.</summary>
    public const string CountryInvalid = "The billing country must be a known ISO 3166-1 alpha-2 code.";

    /// <summary>AF-02: a Brazilian customer's CPF or CNPJ must be valid.</summary>
    public const string TaxNumberInvalid = "The tax number is not a valid CPF or CNPJ.";

    /// <summary>AF-02 (FR-CU-02).</summary>
    public const string ReferenceInvalid = "The reference must be at most 200 characters.";

    /// <summary>Step 3: customers are found by one of the two.</summary>
    public const string LookupRequired = "Give an email or a reference to find customers by.";

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>(
        AppMessages.StatusCodes)
    {
        [Created] = 201,
        [Retrieved] = 200,
        [Found] = 200,
        [NotFound] = 404,
        [EmailTaken] = 409,
        [EmailInvalid] = 400,
        [NameInvalid] = 400,
        [CountryInvalid] = 400,
        [TaxNumberInvalid] = 400,
        [ReferenceInvalid] = 400,
        [LookupRequired] = 400
    };
}

/// <summary>UC-40, seller area: members search and view the seller's customers; an Owner or Admin exports one's data.</summary>
public static class SellerCustomerMessages
{
    /// <summary>Steps 1 and 2.</summary>
    public const string Found = "The customers were found.";

    /// <summary>Step 3.</summary>
    public const string Retrieved = "The customer was retrieved.";

    /// <summary>Step 4 (FR-CU-05).</summary>
    public const string Exported = "The customer's data was exported.";

    /// <summary>AF-03 (FR-AU-07).</summary>
    public const string NotFound = "No customer of this seller has that identifier.";

    /// <summary>UC-41 steps 2 to 5 (FR-CU-06).</summary>
    public const string Erased = "The customer's personal data was deleted.";

    /// <summary>UC-41 AF-02.</summary>
    public const string AlreadyErased = "The customer's personal data was already deleted.";

    /// <summary>UC-41 step 2: a subscription cannot end while a payment of its open bill is being confirmed (FR-GW-16).</summary>
    public const string PaymentSettling =
        "A payment of this customer is still being confirmed. Try again once it settles.";

    /// <summary>UC-41: the erasure could not be saved; nothing of it was.</summary>
    public const string EraseFailed = "The customer's personal data could not be deleted right now. Try again later.";

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>(
        SellerAccessMessages.StatusCodes)
    {
        [Found] = 200,
        [Retrieved] = 200,
        [Exported] = 200,
        [Erased] = 200,
        [NotFound] = 404,
        [AlreadyErased] = 409,
        [PaymentSettling] = 409,
        [EraseFailed] = 503
    };
}
