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

    public string? CardIssuerCountry { get; init; }

    public string? CardBrand { get; init; }

    public string? CardLast4 { get; init; }

    /// <summary><c>YYYY-MM</c>.</summary>
    public string? CardExpiry { get; init; }

    public long? AuthorizedAmount { get; init; }

    public SavedMethodState State { get; private set; } = SavedMethodState.Usable;

    public DateTimeOffset CreatedAt { get; init; }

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

    /// <summary>FR-PM-09: its company reports it revoked or no longer chargeable.</summary>
    public void MarkUnusable() => State = SavedMethodState.Unusable;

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
            CardExpiry = $"{expiryYear:D4}-{expiryMonth:D2}",
            CardIssuerCountry = issuerCountry,
            CreatedAt = now
        };
}
