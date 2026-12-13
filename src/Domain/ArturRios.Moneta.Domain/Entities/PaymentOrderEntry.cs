using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     One account's place in a seller's payment order for a method and currency (System Requirements Document §4.5):
///     checkouts use the first available account and fall back along the order (FR-PA-09, BR-11).
/// </summary>
public class PaymentOrderEntry : Entity<long>
{
    public long SellerId { get; init; }

    public PaymentMethodKind Method { get; init; }

    /// <summary>BRL or USD; Pix only BRL.</summary>
    public string Currency { get; init; } = string.Empty;

    public long PaymentAccountId { get; init; }

    public PaymentAccount PaymentAccount { get; init; } = null!;

    /// <summary>From 1.</summary>
    public int Position { get; set; }
}

/// <summary>The payment orders' rules (FR-PA-08, FR-PA-09).</summary>
public static class PaymentOrders
{
    /// <summary>
    ///     The entries that put <paramref name="account" /> last in every order it can serve, after
    ///     <paramref name="existing" />, the seller's entries as they stand (FR-PA-08).
    /// </summary>
    public static List<PaymentOrderEntry> Append(PaymentAccount account, IReadOnlyCollection<PaymentOrderEntry> existing) =>
    [
        .. account.Serves.Select(served => new PaymentOrderEntry
        {
            SellerId = account.SellerId,
            Method = served.Method,
            Currency = served.Currency,
            PaymentAccount = account,
            Position = existing.Where(entry => entry.Method == served.Method && entry.Currency == served.Currency)
                .Select(entry => entry.Position).DefaultIfEmpty(0).Max() + 1
        })
    ];
}
