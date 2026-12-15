using System.Text.Json;
using System.Text.Json.Serialization;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A paid bill's receipt (System Requirements Document §4.12), numbered in sequence within its seller (FR-IV-03). Its
///     <see cref="Content" /> keeps the seller's, the customer's, the bill's and the payment's data as of payment, so
///     it reads the same after a customer's personal data is deleted (FR-CU-07).
/// </summary>
public class Receipt : Entity<long>
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long BillId { get; init; }

    public Bill Bill { get; init; } = null!;

    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    /// <summary>Unique within the seller, from its <see cref="Seller.NextReceiptNumber" />.</summary>
    public long Number { get; init; }

    /// <summary><see cref="ReceiptContent" />, as JSON.</summary>
    public string Content { get; init; } = "{}";

    public DateTimeOffset IssuedAt { get; init; }

    /// <summary>The receipt of <paramref name="bill" />, with the next number of its seller.</summary>
    /// <param name="bill">Paid, with its seller, customer and lines loaded.</param>
    /// <param name="payment">The payment that paid it, with its saved method loaded; none for a bill of zero.</param>
    /// <param name="now">When it is issued.</param>
    /// <exception cref="InvalidOperationException">The bill is not paid.</exception>
    public static Receipt Issue(Bill bill, Payment? payment, DateTimeOffset now)
    {
        if (bill.State != BillState.Paid)
        {
            throw new InvalidOperationException("Only a paid bill has a receipt.");
        }

        var seller = bill.Seller;
        var customer = bill.Customer;
        var content = new ReceiptContent(
            new ReceiptSeller(seller.Name, seller.Country, seller.TaxNumber),
            new ReceiptCustomer(customer.Name, customer.Email, customer.BillingCountry, customer.TaxNumber),
            new ReceiptBill(bill.PublicId, bill.Reason, bill.Currency, bill.Total, bill.PaidAt ?? now,
                bill.PeriodStart, bill.PeriodEnd,
                [.. bill.Lines.Select(line => new ReceiptLine(line.Description, line.Quantity, line.Amount))]),
            payment is null
                ? null
                : new ReceiptPayment(payment.Method, payment.PaymentMethod?.CardBrand,
                    payment.PaymentMethod?.CardLast4));

        var receipt = new Receipt
        {
            Bill = bill,
            Seller = seller,
            Number = seller.NextReceiptNumber++,
            Content = JsonSerializer.Serialize(content, s_json),
            IssuedAt = now
        };
        bill.Receipt = receipt;

        return receipt;
    }

    /// <summary>Its <see cref="Content" />.</summary>
    public ReceiptContent Read() => JsonSerializer.Deserialize<ReceiptContent>(Content, s_json)!;
}

/// <summary>What a receipt says (§4.12): the data as of payment.</summary>
public sealed record ReceiptContent(
    ReceiptSeller Seller,
    ReceiptCustomer Customer,
    ReceiptBill Bill,
    ReceiptPayment? Payment);

public sealed record ReceiptSeller(string Name, string Country, string? TaxNumber);

public sealed record ReceiptCustomer(string? Name, string? Email, string Country, string? TaxNumber);

public sealed record ReceiptBill(
    Guid Id,
    BillReason Reason,
    string Currency,
    long Total,
    DateTimeOffset PaidAt,
    DateTimeOffset? PeriodStart,
    DateTimeOffset? PeriodEnd,
    IReadOnlyList<ReceiptLine> Lines);

public sealed record ReceiptLine(string Description, int Quantity, long Amount);

public sealed record ReceiptPayment(PaymentKind Method, string? CardBrand, string? CardLast4);
