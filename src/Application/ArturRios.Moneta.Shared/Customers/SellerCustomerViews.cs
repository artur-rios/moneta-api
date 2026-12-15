using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Apps;

namespace ArturRios.Moneta.Shared.Customers;

/// <summary>UC-40 steps 1 and 2: a customer in the seller area's search.</summary>
public sealed record SellerCustomerView(
    Guid Id,
    string? Email,
    string? Name,
    string BillingCountry,
    string? Reference,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DeletedAt)
{
    public static SellerCustomerView From(Customer customer) => new(customer.PublicId, customer.Email, customer.Name,
        customer.BillingCountry, customer.Reference, customer.CreatedAt, customer.DeletedAt);
}

/// <summary>
///     UC-40 step 3: a customer's page in the seller area: their details, subscriptions, and bills with their payments
///     and refunds, as the customer area shows them, so a member can refund a payment from it (UC-34).
/// </summary>
public sealed record SellerCustomerDetailView(
    Guid Id,
    string? Email,
    string? Name,
    string BillingCountry,
    string? TaxNumber,
    string? Reference,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DeletedAt,
    IReadOnlyList<CustomerSubscriptionView> Subscriptions,
    IReadOnlyList<CustomerBillView> Bills);

/// <summary>UC-40 step 4 (FR-CU-05): everything Moneta keeps about a customer for their seller, as one document.</summary>
public sealed record CustomerExport(
    DateTimeOffset ExportedAt,
    string Seller,
    ExportedCustomer Customer,
    IReadOnlyList<AppSubscriptionView> Subscriptions,
    IReadOnlyList<AppBillView> Bills,
    IReadOnlyList<AppPaymentView> Payments,
    IReadOnlyList<AppRefundView> Refunds,
    IReadOnlyList<ExportedReceipt> Receipts,
    IReadOnlyList<CustomerMethodView> PaymentMethods);

/// <summary>The customer's own data in an export.</summary>
public sealed record ExportedCustomer(
    Guid Id,
    string? Email,
    string? Name,
    string BillingCountry,
    string? TaxNumber,
    string? Reference,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DeletedAt)
{
    public static ExportedCustomer From(Customer customer) => new(customer.PublicId, customer.Email, customer.Name,
        customer.BillingCountry, customer.TaxNumber, customer.Reference, customer.CreatedAt, customer.DeletedAt);
}

/// <summary>A receipt in an export, with what it kept as of payment.</summary>
public sealed record ExportedReceipt(Guid Id, long Number, DateTimeOffset IssuedAt, ReceiptContent Content)
{
    public static ExportedReceipt From(Receipt receipt) =>
        new(receipt.PublicId, receipt.Number, receipt.IssuedAt, receipt.Read());
}
