using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A customer's saved payment method (System Requirements Document §4.8): only the company's tokens and, for a
///     card, its public details (FR-PM-04). It is charged only through the account that saved it (FR-PM-06).
/// </summary>
public class PaymentMethod : Entity<long>
{
    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long CustomerId { get; init; }

    public Customer Customer { get; init; } = null!;

    public long PaymentAccountId { get; init; }

    public PaymentAccount PaymentAccount { get; init; } = null!;

    public SavedMethodKind Kind { get; init; }

    public string Token { get; init; } = string.Empty;

    public string CompanyCustomerToken { get; init; } = string.Empty;

    public string? CardIssuerCountry { get; private set; }

    public string? CardBrand { get; private set; }

    public string? CardLast4 { get; private set; }

    /// <summary><c>YYYY-MM</c>.</summary>
    public string? CardExpiry { get; private set; }

    public long? AuthorizedAmount { get; init; }

    public SavedMethodState State { get; private set; } = SavedMethodState.Usable;

    public DateTimeOffset CreatedAt { get; init; }

    /// <summary>When its customer removed it (UC-32).</summary>
    public DateTimeOffset? RemovedAt { get; private set; }

    /// <summary>UC-32 AF-02: removed in Moneta, and still to be removed at its company.</summary>
    public bool RemovalDue { get; private set; }

    /// <summary>When its removal at the company was last tried, so a company that cannot be reached waits its turn.</summary>
    public DateTimeOffset? RemovalTriedAt { get; private set; }

    /// <summary>
    ///     Whether it can be charged: not reported unusable (FR-PM-09), and its account not removed (FR-PA-11). The first
    ///     release charges cards only.
    /// </summary>
    public bool Usable => State == SavedMethodState.Usable && Kind == SavedMethodKind.Card &&
                          PaymentAccount.State == PaymentAccountState.Active;

    /// <summary>BR-55: a card issued in Brazil is charged in BRL alone.</summary>
    public bool OnlyPaysBrl(string currency) =>
        Kind == SavedMethodKind.Card && CardIssuerCountry == "BR" && currency != "BRL";

    /// <summary>Whether the account that saved it, and alone charges it (FR-PM-06), takes <paramref name="currency" />.</summary>
    public bool AccountTakes(string currency) => PaymentAccount.Currencies.Contains(currency);

    /// <summary>FR-PM-09: its company reports it revoked or no longer chargeable. A removed method stays removed.</summary>
    public void MarkUnusable()
    {
        if (State == SavedMethodState.Usable)
        {
            State = SavedMethodState.Unusable;
        }
    }

    /// <summary>UC-32 step 1 (FR-PM-07): Moneta stops using it at once; its company removes it next (AF-02).</summary>
    public void Remove(DateTimeOffset now)
    {
        State = SavedMethodState.Removed;
        RemovedAt = now;
        RemovalDue = true;
    }

    /// <summary>UC-32 AF-02: the company could not be reached; it is tried again later.</summary>
    public void RemovalTried(DateTimeOffset now) => RemovalTriedAt = now;

    /// <summary>
    ///     FR-PM-11: its company updated the card, such as with a new expiry or number; its details become the
    ///     company's.
    /// </summary>
    public void UpdateCard(string brand, string last4, int expiryMonth, int expiryYear, string? issuerCountry)
    {
        CardBrand = brand;
        CardLast4 = last4;
        CardExpiry = Expiry(expiryMonth, expiryYear);
        CardIssuerCountry = issuerCountry;
    }

    /// <summary>UC-32 step 2: the company removed it, or no longer held it.</summary>
    public void RemovedAtCompany() => RemovalDue = false;

    public static PaymentMethod Card(Customer customer, PaymentAccount account, string token, string customerToken,
        string brand, string last4, int expiryMonth, int expiryYear, string? issuerCountry, DateTimeOffset now) => new()
        {
            Customer = customer,
            PaymentAccount = account,
            Kind = SavedMethodKind.Card,
            Token = token,
            CompanyCustomerToken = customerToken,
            CardBrand = brand,
            CardLast4 = last4,
            CardExpiry = Expiry(expiryMonth, expiryYear),
            CardIssuerCountry = issuerCountry,
            CreatedAt = now
        };

    private static string Expiry(int month, int year) => $"{year:D4}-{month:D2}";
}
