using System.Text.Json;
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

    /// <summary>
    ///     What is wrong with an Owner's order of <paramref name="requested" /> accounts for a method and currency
    ///     (UC-09 AF-02, AF-03), given the seller's <paramref name="active" /> accounts: an account named twice, one that
    ///     is unknown or removed, one that cannot serve the order, and, after those, each that serves it but is left out.
    /// </summary>
    public static List<PaymentOrderProblem> Check(PaymentMethodKind method, string currency,
        IReadOnlyList<Guid> requested, IReadOnlyCollection<PaymentAccount> active)
    {
        var problems = new List<PaymentOrderProblem>();
        var seen = new HashSet<Guid>();

        foreach (var id in requested)
        {
            var account = active.FirstOrDefault(x => x.PublicId == id);

            if (!seen.Add(id))
            {
                problems.Add(new PaymentOrderProblem(PaymentOrderProblemKind.Repeated, id, account?.Company));
            }
            else if (account is null)
            {
                problems.Add(new PaymentOrderProblem(PaymentOrderProblemKind.Unknown, id, null));
            }
            else if (!account.Serves.Contains((method, currency)))
            {
                problems.Add(new PaymentOrderProblem(PaymentOrderProblemKind.CannotServe, id, account.Company));
            }
        }

        problems.AddRange(active.Where(account => account.Serves.Contains((method, currency)) &&
                                                  !seen.Contains(account.PublicId))
            .Select(account =>
                new PaymentOrderProblem(PaymentOrderProblemKind.LeftOut, account.PublicId, account.Company)));

        return problems;
    }

    /// <summary>
    ///     How <paramref name="account" />'s place in the orders follows what it serves now, such as after its
    ///     credentials were replaced (UC-10): its entries in orders it no longer serves are stale, and it goes last in
    ///     each order it serves without being in it (FR-PA-08). <paramref name="existing" /> holds the seller's entries.
    /// </summary>
    public static (List<PaymentOrderEntry> Stale, List<PaymentOrderEntry> Added) Follow(PaymentAccount account,
        IReadOnlyCollection<PaymentOrderEntry> existing)
    {
        var served = account.Serves;
        var own = existing.Where(entry => entry.PaymentAccount.PublicId == account.PublicId).ToList();
        List<PaymentOrderEntry> stale = [.. own.Where(entry => !served.Contains((entry.Method, entry.Currency)))];
        List<PaymentOrderEntry> added =
        [
            .. served.Where(pair => own.All(entry => (entry.Method, entry.Currency) != pair))
                .Select(pair => new PaymentOrderEntry
                {
                    SellerId = account.SellerId,
                    Method = pair.Method,
                    Currency = pair.Currency,
                    PaymentAccount = account,
                    PaymentAccountId = account.Id,
                    Position = existing.Except(stale)
                        .Where(entry => entry.Method == pair.Method && entry.Currency == pair.Currency)
                        .Select(entry => entry.Position).DefaultIfEmpty(0).Max() + 1
                })
        ];

        return (stale, added);
    }

    /// <summary>The entries of an order of <paramref name="accounts" />, in that order, from position 1 (FR-PA-09).</summary>
    public static List<PaymentOrderEntry> Place(long sellerId, PaymentMethodKind method, string currency,
        IReadOnlyList<PaymentAccount> accounts) =>
    [
        .. accounts.Select((account, index) => new PaymentOrderEntry
        {
            SellerId = sellerId,
            Method = method,
            Currency = currency,
            PaymentAccount = account,
            PaymentAccountId = account.Id,
            Position = index + 1
        })
    ];

    /// <summary>
    ///     The change-history entry of an order an Owner changed (FR-RP-04): the accounts before and after, by identifier
    ///     and company; null when the order is the same.
    /// </summary>
    public static ChangeEntry? Record(Seller seller, PaymentMethodKind method, string currency,
        IReadOnlyList<PaymentAccount> before, IReadOnlyList<PaymentAccount> after, Guid actor, DateTimeOffset now) =>
        before.Select(x => x.PublicId).SequenceEqual(after.Select(x => x.PublicId))
            ? null
            : new ChangeEntry
            {
                SellerId = seller.Id,
                Actor = actor,
                RecordKind = ChangeRecordKind.PaymentAccount,
                RecordId = seller.PublicId,
                Before = OrderJson(method, currency, before),
                After = OrderJson(method, currency, after),
                At = now
            };

    private static string OrderJson(PaymentMethodKind method, string currency,
        IReadOnlyList<PaymentAccount> accounts) => JsonSerializer.Serialize(new
        {
            method = method.ToString(),
            currency,
            accounts = accounts.Select(account => new { id = account.PublicId, company = account.Company })
        });
}

/// <summary>What <see cref="PaymentOrders.Check" /> finds wrong with an account in an order.</summary>
public enum PaymentOrderProblemKind
{
    Repeated,
    Unknown,
    CannotServe,
    LeftOut
}

/// <summary>An account <see cref="PaymentOrders.Check" /> finds wrong in an order; its company when it is known.</summary>
public sealed record PaymentOrderProblem(PaymentOrderProblemKind Kind, Guid AccountId, string? Company);
