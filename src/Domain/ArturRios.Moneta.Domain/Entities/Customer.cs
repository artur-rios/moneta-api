using ArturRios.Data.Relational.Core.Entities;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A seller's customer (System Requirements Document §4.8): known by an email unique in the seller, ignoring case
///     (FR-CU-01). Only the App API sets the app's reference (FR-CU-02).
/// </summary>
public class Customer : Entity<long>
{
    public const int EmailMaxLength = 254;
    public const int NameMaxLength = 200;
    public const int ReferenceMaxLength = 200;

    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    /// <summary>As given; erased when the customer's personal data is deleted (FR-CU-06).</summary>
    public string? Email { get; private set; }

    /// <summary>The email trimmed and lower-cased, unique in the seller.</summary>
    public string? NormalizedEmail { get; private set; }

    public string? Name { get; private set; }

    /// <summary>ISO 3166-1 alpha-2; decides the currency (FR-CK-08) and the language.</summary>
    public string BillingCountry { get; private set; } = string.Empty;

    public string? TaxNumber { get; private set; }

    public string? Reference { get; private set; }

    /// <summary>The products the customer already had a trial of (FR-CK-25).</summary>
    public List<long> TrialProducts { get; init; } = [];

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public bool HadTrialOf(long productId) => TrialProducts.Contains(productId);

    /// <summary>FR-CK-25: a customer has one trial per product.</summary>
    public void RecordTrial(long productId)
    {
        if (!TrialProducts.Contains(productId))
        {
            TrialProducts.Add(productId);
        }
    }

    public static string Normalize(string email) => email.Trim().ToLowerInvariant();

    /// <summary>
    ///     UC-39 step 3 (FR-CA-06): the customer corrects their name, billing country and tax number; a Brazilian number
    ///     is kept without punctuation, and a blank one is cleared. Their subscriptions keep their currency (AF-04).
    /// </summary>
    public void ChangeDetails(string name, string billingCountry, string? taxNumber)
    {
        Name = name.Trim();
        BillingCountry = billingCountry.Trim().ToUpperInvariant();
        TaxNumber = string.IsNullOrWhiteSpace(taxNumber) ? null : TaxNumbers.Normalize(taxNumber, BillingCountry);
    }

    /// <summary>
    ///     UC-41 step 3 (FR-CU-06): their name, email, tax number and reference are erased; the billing country and dates
    ///     stay with the fiscal records they belong to (FR-CU-07). Once only (AF-02).
    /// </summary>
    public void Erase(DateTimeOffset now)
    {
        if (DeletedAt is not null)
        {
            throw new InvalidOperationException("The customer's personal data was already deleted.");
        }

        Email = null;
        NormalizedEmail = null;
        Name = null;
        TaxNumber = null;
        Reference = null;
        DeletedAt = now;
    }

    public static Customer Create(Seller seller, string email, string name, string billingCountry, string? reference,
        DateTimeOffset now, string? taxNumber = null) => new()
        {
            TaxNumber = taxNumber,
            Seller = seller,
            Email = email.Trim(),
            NormalizedEmail = Normalize(email),
            Name = name,
            BillingCountry = billingCountry.ToUpperInvariant(),
            Reference = reference,
            CreatedAt = now
        };
}
