using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Apps;

/// <summary>An amount in one currency, in minor units (System Requirements Document §5.11).</summary>
public sealed record AppAmount(string Currency, long Amount);

/// <summary>The App API's Price (§5.11): one amount per currency it has.</summary>
public sealed record AppPriceView(
    Guid Id,
    Guid ProductId,
    IReadOnlyList<AppAmount> Amounts,
    PriceInterval? Interval,
    int? TrialDays,
    bool PerSeat)
{
    public static AppPriceView From(Price price)
    {
        List<AppAmount> amounts = [];

        if (price.AmountBrl is { } brl)
        {
            amounts.Add(new AppAmount("BRL", brl));
        }

        if (price.AmountUsd is { } usd)
        {
            amounts.Add(new AppAmount("USD", usd));
        }

        return new AppPriceView(price.PublicId, price.Product.PublicId, amounts, price.Interval, price.TrialDays,
            price.PerSeat);
    }
}

/// <summary>The App API's Product (§5.11), with its prices not archived.</summary>
public sealed record AppProductView(
    Guid Id,
    string Name,
    string? Description,
    ProductKind Kind,
    IReadOnlyList<AppPriceView> Prices)
{
    public static AppProductView From(Product product, IEnumerable<Price> prices) =>
        new(product.PublicId, product.Name, product.Description, product.Kind, [.. prices.Select(AppPriceView.From)]);
}

/// <summary>The App API's Checkout (§5.11); every field is always present, <c>null</c> when not set.</summary>
public sealed record AppCheckoutView(
    Guid Id,
    Uri Url,
    CheckoutState State,
    Guid PriceId,
    int Quantity,
    string? CouponCode,
    Guid? CustomerId,
    string? Email,
    string? Reference,
    IReadOnlyDictionary<string, string> Metadata,
    string? Currency,
    long? Total,
    string SuccessUrl,
    string CancelUrl,
    DateTimeOffset ExpiresAt,
    Guid? SubscriptionId,
    Guid? BillId)
{
    /// <param name="checkout">The checkout, with its price, coupon and customer loaded.</param>
    /// <param name="url">Its page (FR-CK-05).</param>
    public static AppCheckoutView From(Checkout checkout, Uri url) => new(checkout.PublicId, url, checkout.State,
        checkout.Price.PublicId, checkout.Quantity, checkout.Coupon?.Code, checkout.Customer?.PublicId,
        checkout.Email, checkout.Reference, checkout.MetadataEntries, checkout.Currency, checkout.Total,
        checkout.SuccessUrl, checkout.CancelUrl, checkout.ExpiresAt, checkout.Subscription?.PublicId,
        checkout.Bill?.PublicId);
}

/// <summary>The App API's Subscription (§5.11).</summary>
public sealed record AppSubscriptionView(
    Guid Id,
    Guid CustomerId,
    Guid PriceId,
    int Quantity,
    string? CouponCode,
    string Currency,
    SubscriptionState State,
    bool GivesAccess,
    DateTimeOffset CurrentPeriodStart,
    DateTimeOffset CurrentPeriodEnd,
    DateTimeOffset? TrialEnd,
    bool CancelAtPeriodEnd,
    DateTimeOffset? CanceledAt,
    DateTimeOffset? SuspendedAt,
    Guid? ScheduledPriceId,
    int? ScheduledQuantity,
    IReadOnlyDictionary<string, string> Metadata)
{
    private static readonly System.Text.Json.JsonSerializerOptions s_json = new(System.Text.Json.JsonSerializerDefaults.Web);

    /// <param name="subscription">With its customer, price and coupon loaded.</param>
    /// <param name="scheduledPrice">The price scheduled for the next renewal, if any.</param>
    public static AppSubscriptionView From(Subscription subscription, Price? scheduledPrice = null) => new(
        subscription.PublicId, subscription.Customer.PublicId, subscription.Price.PublicId, subscription.Quantity,
        subscription.Coupon?.Code, subscription.Currency, subscription.State, subscription.GivesAccess,
        subscription.CurrentPeriodStart, subscription.CurrentPeriodEnd, subscription.TrialEnd,
        subscription.CancelAtPeriodEnd, subscription.CanceledAt, subscription.SuspendedAt,
        (scheduledPrice ?? subscription.ScheduledPrice)?.PublicId,
        subscription.ScheduledQuantity,
        System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(subscription.Metadata, s_json) ?? []);
}

/// <summary>A bill's line in the App API (§5.11).</summary>
public sealed record AppBillLine(string Description, int Quantity, long Amount);

/// <summary>The App API's Bill (§5.11).</summary>
public sealed record AppBillView(
    Guid Id,
    Guid CustomerId,
    Guid? SubscriptionId,
    BillReason Reason,
    string Currency,
    long Total,
    DateTimeOffset DueAt,
    BillState State,
    DateTimeOffset? PaidAt,
    DateTimeOffset? PeriodStart,
    DateTimeOffset? PeriodEnd,
    IReadOnlyList<AppBillLine> Lines)
{
    /// <param name="bill">With its customer, subscription and lines loaded.</param>
    public static AppBillView From(Bill bill) => new(bill.PublicId, bill.Customer.PublicId,
        bill.Subscription?.PublicId, bill.Reason, bill.Currency, bill.Total, bill.DueAt, bill.State, bill.PaidAt,
        bill.PeriodStart, bill.PeriodEnd, [.. bill.Lines.Select(line => new AppBillLine(line.Description,
            line.Quantity, line.Amount))]);
}

/// <summary>The App API's Payment (§5.11).</summary>
public sealed record AppPaymentView(
    Guid Id,
    Guid BillId,
    PaymentKind Method,
    long Amount,
    string Currency,
    PaymentState State,
    PaymentFailureKind? FailureKind,
    string? FailureReason,
    int Attempt,
    DateTimeOffset CreatedAt,
    DateTimeOffset? SettledAt)
{
    /// <param name="payment">With its bill loaded.</param>
    public static AppPaymentView From(Payment payment) => new(payment.PublicId, payment.Bill.PublicId, payment.Method,
        payment.Amount, payment.Bill.Currency, payment.State, payment.FailureKind, payment.FailureReason,
        payment.Attempt, payment.CreatedAt, payment.SettledAt);
}

/// <summary>§5.11's Session link: the address that opens the customer's area once, and when it stops working (FR-CA-01).</summary>
public sealed record AppSessionLinkView(Uri Url, DateTimeOffset ExpiresAt);

/// <summary>The App API's Refund (§5.11).</summary>
public sealed record AppRefundView(
    Guid Id,
    Guid PaymentId,
    long Amount,
    string Currency,
    RefundKind Kind,
    RefundState State)
{
    /// <param name="refund">With its payment and the payment's bill loaded.</param>
    public static AppRefundView From(Refund refund) => new(refund.PublicId, refund.Payment.PublicId, refund.Amount,
        refund.Payment.Bill.Currency, refund.Kind, refund.State);
}

/// <summary>The App API's Dispute (§5.11).</summary>
public sealed record AppDisputeView(
    Guid Id,
    Guid PaymentId,
    long Amount,
    string Currency,
    string? Reason,
    DateTimeOffset? AnswerBy,
    DisputeState State)
{
    /// <param name="dispute">With its payment and the payment's bill loaded.</param>
    public static AppDisputeView From(Dispute dispute) => new(dispute.PublicId, dispute.Payment.PublicId,
        dispute.Amount, dispute.Payment.Bill.Currency, dispute.Reason, dispute.AnswerBy, dispute.State);
}

/// <summary>The App API's Customer (§5.11); after a deletion (FR-CU-06) the erased fields are <c>null</c>.</summary>
public sealed record AppCustomerView(
    Guid Id,
    string? Email,
    string? Name,
    string BillingCountry,
    string? Reference,
    DateTimeOffset? DeletedAt)
{
    public static AppCustomerView From(Customer customer) => new(customer.PublicId, customer.Email, customer.Name,
        customer.BillingCountry, customer.Reference, customer.DeletedAt);
}

/// <summary>UC-40 step 3 (App API): a Customer with its subscriptions, bills and payments (§5.11).</summary>
public sealed record AppCustomerRecordsView(
    Guid Id,
    string? Email,
    string? Name,
    string BillingCountry,
    string? Reference,
    DateTimeOffset? DeletedAt,
    IReadOnlyList<AppSubscriptionView> Subscriptions,
    IReadOnlyList<AppBillView> Bills,
    IReadOnlyList<AppPaymentView> Payments);
