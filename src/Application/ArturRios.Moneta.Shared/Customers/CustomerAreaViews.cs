using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;

namespace ArturRios.Moneta.Shared.Customers;

/// <summary>A saved payment method as its customer sees it: what it is, never its tokens.</summary>
public sealed record CustomerMethodView(
    Guid Id,
    SavedMethodKind Kind,
    string? CardBrand,
    string? CardLast4,
    string? CardExpiry,
    SavedMethodState State)
{
    public static CustomerMethodView From(PaymentMethod method) => new(method.PublicId, method.Kind, method.CardBrand,
        method.CardLast4, method.CardExpiry, method.State);
}

/// <summary>The change a subscription takes at its next renewal (UC-28), as its customer sees it.</summary>
public sealed record CustomerScheduledChangeView(
    Guid PriceId,
    string ProductName,
    long? UnitAmount,
    PriceInterval? Interval,
    int Quantity,
    DateTimeOffset At);

/// <summary>UC-39 step 1 (FR-CA-04): a subscription in the customer area.</summary>
public sealed record CustomerSubscriptionView(
    Guid Id,
    SubscriptionState State,
    string ProductName,
    Guid PriceId,
    string Currency,
    long? UnitAmount,
    PriceInterval? Interval,
    bool PerSeat,
    int Quantity,
    string? CouponCode,
    DateTimeOffset CurrentPeriodStart,
    DateTimeOffset CurrentPeriodEnd,
    DateTimeOffset? TrialEnd,
    bool CancelAtPeriodEnd,
    DateTimeOffset? CanceledAt,
    DateTimeOffset? SuspendedAt,
    DateTimeOffset? NextChargeAt,
    long? NextChargeAmount,
    CustomerScheduledChangeView? ScheduledChange,
    CustomerMethodView? DefaultMethod,
    CustomerMethodView? BackupMethod)
{
    /// <summary>The amount of <paramref name="price" /> in <paramref name="currency" />, if it has one.</summary>
    public static long? AmountOf(Price price, string currency) => currency switch
    {
        "BRL" => price.AmountBrl,
        "USD" => price.AmountUsd,
        _ => null
    };

    /// <summary>
    ///     A subscription that will renew shows when and for how much: at the end of its period, at the terms scheduled
    ///     for it. One past due, suspended, canceled or canceling shows no next charge.
    /// </summary>
    /// <param name="subscription">With its price, product, scheduled price and its product, coupon and methods loaded.</param>
    public static CustomerSubscriptionView From(Subscription subscription)
    {
        var renews = subscription.State is SubscriptionState.Trialing or SubscriptionState.Active &&
                     !subscription.CancelAtPeriodEnd;
        var scheduled = subscription.ScheduledPrice is not null || subscription.ScheduledQuantity is not null
            ? subscription.ScheduledPrice ?? subscription.Price
            : null;

        return new CustomerSubscriptionView(subscription.PublicId, subscription.State,
            subscription.Price.Product.Name, subscription.Price.PublicId, subscription.Currency,
            AmountOf(subscription.Price, subscription.Currency), subscription.Price.Interval, subscription.Price.PerSeat,
            subscription.Quantity, subscription.Coupon?.Code, subscription.CurrentPeriodStart,
            subscription.CurrentPeriodEnd, subscription.TrialEnd, subscription.CancelAtPeriodEnd,
            subscription.CanceledAt, subscription.SuspendedAt, renews ? subscription.CurrentPeriodEnd : null,
            renews ? subscription.NextTotal() : null,
            scheduled is null || !renews
                ? null
                : new CustomerScheduledChangeView(scheduled.PublicId, scheduled.Product.Name,
                    AmountOf(scheduled, subscription.Currency), scheduled.Interval,
                    subscription.ScheduledQuantity ?? subscription.Quantity, subscription.CurrentPeriodEnd),
            subscription.DefaultMethod is { } main ? CustomerMethodView.From(main) : null,
            subscription.BackupMethod is { } backup ? CustomerMethodView.From(backup) : null);
    }
}

/// <summary>A payment of one of the customer's bills, with the card it was charged to, if any.</summary>
public sealed record CustomerPaymentView(
    Guid Id,
    PaymentKind Method,
    long Amount,
    PaymentState State,
    PaymentFailureKind? FailureKind,
    string? CardBrand,
    string? CardLast4,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SettledAt,
    IReadOnlyList<CustomerRefundView> Refunds,
    CustomerRefundOption? RefundOption)
{
    /// <param name="payment">With its saved method, refunds and dispute loaded.</param>
    /// <param name="now">
    ///     For the customer area: how the customer may get the payment back (UC-33 step 1, AF-01); null leaves it out.
    /// </param>
    public static CustomerPaymentView From(Payment payment, DateTimeOffset? now = null) => new(payment.PublicId,
        payment.Method, payment.Amount, payment.State, payment.FailureKind, payment.PaymentMethod?.CardBrand,
        payment.PaymentMethod?.CardLast4, payment.CreatedAt, payment.SettledAt,
        [.. payment.Refunds.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Select(CustomerRefundView.From)],
        now is { } at ? payment.CustomerRefund(at) : null);
}

/// <summary>A refund of a payment in the customer area (FR-CA-05): Pending until its company settles it.</summary>
public sealed record CustomerRefundView(
    Guid Id,
    long Amount,
    RefundKind Kind,
    RefundState State,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SettledAt)
{
    public static CustomerRefundView From(Refund refund) => new(refund.PublicId, refund.Amount, refund.Kind,
        refund.State, refund.CreatedAt, refund.SettledAt);
}

/// <summary>UC-39 step 2 (FR-CA-05): a bill in the customer area, with its lines and payments.</summary>
public sealed record CustomerBillView(
    Guid Id,
    Guid? SubscriptionId,
    BillReason Reason,
    string Currency,
    long Total,
    DateTimeOffset DueAt,
    BillState State,
    DateTimeOffset? PaidAt,
    DateTimeOffset? PeriodStart,
    DateTimeOffset? PeriodEnd,
    IReadOnlyList<AppBillLine> Lines,
    IReadOnlyList<CustomerPaymentView> Payments,
    bool Payable,
    Guid? ReceiptId,
    long? ReceiptNumber)
{
    /// <param name="bill">With its subscription, lines and receipt loaded.</param>
    /// <param name="payments">The bill's payments, oldest first.</param>
    /// <param name="now">For the customer area: how each payment may be refunded (UC-33).</param>
    public static CustomerBillView From(Bill bill, IEnumerable<Payment> payments, DateTimeOffset? now = null) =>
        new(bill.PublicId, bill.Subscription?.PublicId, bill.Reason, bill.Currency, bill.Total, bill.DueAt, bill.State,
            bill.PaidAt, bill.PeriodStart, bill.PeriodEnd,
            [.. bill.Lines.Select(line => new AppBillLine(line.Description, line.Quantity, line.Amount))],
            [.. payments.Select(payment => CustomerPaymentView.From(payment, now))], bill.PayableByCustomer,
            bill.Receipt?.PublicId, bill.Receipt?.Number);
}

/// <summary>UC-36 step 2: a paid bill's receipt, as the customer reads it (FR-CA-05).</summary>
public sealed record CustomerReceiptView(Guid Id, long Number, DateTimeOffset IssuedAt, ReceiptContent Content)
{
    public static CustomerReceiptView From(Receipt receipt) =>
        new(receipt.PublicId, receipt.Number, receipt.IssuedAt, receipt.Read());
}

/// <summary>UC-39 step 3: the billing details a customer reads and corrects (FR-CA-06).</summary>
public sealed record CustomerDetailsView(string? Name, string? Email, string BillingCountry, string? TaxNumber)
{
    public static CustomerDetailsView From(Customer customer) =>
        new(customer.Name, customer.Email, customer.BillingCountry, customer.TaxNumber);
}

/// <summary>
///     UC-28 step 1: a price the customer may move a subscription to, with its amount in the subscription's currency;
///     <paramref name="Current" /> marks the one it has.
/// </summary>
public sealed record CustomerPriceOption(
    Guid Id,
    string ProductName,
    PriceInterval Interval,
    long Amount,
    string Currency,
    bool PerSeat,
    bool Current);

/// <summary>UC-31: a card being added for a subscription, and the card once saved.</summary>
public sealed record MethodSetupView(Guid Id, Guid SubscriptionId, string Currency, CustomerMethodView? Method)
{
    public static MethodSetupView From(MethodSetup setup) => new(setup.PublicId, setup.Subscription.PublicId,
        setup.Currency, setup.PaymentMethod is { } method ? CustomerMethodView.From(method) : null);
}
