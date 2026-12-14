namespace ArturRios.Moneta.Domain.Entities;

/// <summary>The events sent to apps (System Requirements Document §5.9, FR-EV-05).</summary>
public static class EventTypes
{
    public const string CheckoutPaid = "checkout.paid";
    public const string CheckoutFailed = "checkout.failed";
    public const string CheckoutExpired = "checkout.expired";
    public const string CheckoutCanceled = "checkout.canceled";
    public const string SubscriptionCreated = "subscription.created";
    public const string SubscriptionUpdated = "subscription.updated";
    public const string SubscriptionRenewed = "subscription.renewed";
    public const string SubscriptionPastDue = "subscription.past_due";
    public const string SubscriptionSuspended = "subscription.suspended";
    public const string SubscriptionReactivated = "subscription.reactivated";
    public const string SubscriptionCanceled = "subscription.canceled";
    public const string SubscriptionTrialEnding = "subscription.trial_ending";
    public const string BillPaid = "bill.paid";
    public const string PaymentFailed = "payment.failed";
    public const string RefundSucceeded = "refund.succeeded";
    public const string RefundFailed = "refund.failed";
    public const string DisputeOpened = "dispute.opened";
    public const string DisputeClosed = "dispute.closed";
    public const string InvoiceIssued = "invoice.issued";
    public const string InvoiceCanceled = "invoice.canceled";
    public const string CustomerDeleted = "customer.deleted";

    public const int MaxLength = 50;

    public static readonly IReadOnlyList<string> All =
    [
        CheckoutPaid, CheckoutFailed, CheckoutExpired, CheckoutCanceled, SubscriptionCreated, SubscriptionUpdated,
        SubscriptionRenewed, SubscriptionPastDue, SubscriptionSuspended, SubscriptionReactivated, SubscriptionCanceled,
        SubscriptionTrialEnding, BillPaid, PaymentFailed, RefundSucceeded, RefundFailed, DisputeOpened, DisputeClosed,
        InvoiceIssued, InvoiceCanceled, CustomerDeleted
    ];
}
