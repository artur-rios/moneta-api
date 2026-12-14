using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;

namespace ArturRios.Moneta.Shared.Customers;

/// <summary>
///     UC-30 step 2: an overdue bill as its pay page shows it, to anyone holding its link: what it is for and what it
///     costs, never who the customer is or how they pay.
/// </summary>
public sealed record BillPageView(
    Guid Id,
    BillState State,
    bool Payable,
    string SellerName,
    string ProductName,
    SubscriptionState? SubscriptionState,
    string Currency,
    long Total,
    DateTimeOffset DueAt,
    DateTimeOffset? PeriodStart,
    DateTimeOffset? PeriodEnd,
    IReadOnlyList<AppBillLine> Lines)
{
    /// <param name="bill">With its seller, its lines and its subscription's price's product loaded.</param>
    public static BillPageView From(Bill bill) => new(bill.PublicId, bill.State, bill.PayableByCustomer,
        bill.Seller.Name, bill.Subscription?.Price.Product.Name ?? bill.Lines.FirstOrDefault()?.Description ?? string.Empty,
        bill.Subscription?.State, bill.Currency, bill.Total, bill.DueAt, bill.PeriodStart, bill.PeriodEnd,
        [.. bill.Lines.Select(line => new AppBillLine(line.Description, line.Quantity, line.Amount))]);
}
