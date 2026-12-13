using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Payments;

/// <summary>An account in a payment order, by its identifier and company.</summary>
public sealed record PaymentOrderAccountView(Guid Id, string Company);

/// <summary>A payment order (UC-09): the accounts a method and currency's checkouts use, first to last (FR-PA-09).</summary>
public sealed record PaymentOrderView(
    PaymentMethodKind Method,
    string Currency,
    IReadOnlyList<PaymentOrderAccountView> Accounts)
{
    /// <summary>The orders the first release keeps: cards in BRL and in USD (System Requirements Document §1.2).</summary>
    public static readonly IReadOnlyList<(PaymentMethodKind Method, string Currency)> Released =
        [(PaymentMethodKind.Card, "BRL"), (PaymentMethodKind.Card, "USD")];

    /// <summary>
    ///     Every released order, from a seller's <paramref name="entries" /> with their accounts: active accounts only,
    ///     first to last; an order no account serves is empty.
    /// </summary>
    public static List<PaymentOrderView> From(IEnumerable<PaymentOrderEntry> entries)
    {
        var active = entries.Where(entry => entry.PaymentAccount.State == PaymentAccountState.Active).ToList();

        return
        [
            .. Released.Select(order => new PaymentOrderView(order.Method, order.Currency,
            [
                .. active.Where(entry => entry.Method == order.Method && entry.Currency == order.Currency)
                    .OrderBy(entry => entry.Position)
                    .Select(entry => new PaymentOrderAccountView(entry.PaymentAccount.PublicId,
                        entry.PaymentAccount.Company))
            ]))
        ];
    }
}
