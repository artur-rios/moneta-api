using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A refund of a payment, in full or in part (System Requirements Document §4.12). It is written before the company
///     is called, with the idempotency key sent to it, so a call whose outcome is unknown is asked again with the same
///     key and never refunds twice (FR-GW-06).
/// </summary>
public class Refund : Entity<long>
{
    /// <summary><see cref="RequestedBy" /> for a refund Moneta makes on its own (FR-CK-30).</summary>
    public const string ByApi = "api";

    /// <summary><see cref="RequestedBy" /> for a refund the customer asked for within 7 days (FR-RF-01).</summary>
    public const string ByCustomer = "customer";

    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long PaymentId { get; init; }

    public Payment Payment { get; init; } = null!;

    public long Amount { get; init; }

    public RefundKind Kind { get; init; }

    public RefundState State { get; private set; }

    /// <summary>The customer, a member's identity, or the API (§4.12).</summary>
    public string RequestedBy { get; init; } = string.Empty;

    /// <summary>The company's refund id, once it answers.</summary>
    public string? CompanyReference { get; private set; }

    public Guid IdempotencyKey { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? SettledAt { get; private set; }

    /// <summary>When its company was last asked for it, so one whose answer was lost is asked again in time.</summary>
    public DateTimeOffset AskedAt { get; private set; }

    /// <summary>A refund of <paramref name="amount" />, at most what remains of the payment (FR-RF-05), Pending.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The amount is zero or less, or more than what remains.</exception>
    public static Refund Start(Payment payment, long amount, RefundKind kind, string requestedBy, DateTimeOffset now)
    {
        if (amount <= 0 || amount > payment.Refundable)
        {
            throw new ArgumentOutOfRangeException(nameof(amount), amount,
                "A refund is more than zero and at most what remains of the payment.");
        }

        var refund = new Refund
        {
            Payment = payment,
            Amount = amount,
            Kind = kind,
            State = RefundState.Pending,
            RequestedBy = requestedBy,
            IdempotencyKey = Guid.NewGuid(),
            CreatedAt = now,
            AskedAt = now
        };
        payment.Refunds.Add(refund);

        return refund;
    }

    /// <summary>Its company is asked for it again, with the same idempotency key (FR-GW-06).</summary>
    public void Asked(DateTimeOffset now) => AskedAt = now;

    /// <summary>A member's refund in the seller's change history (FR-RP-04).</summary>
    public void Record(Guid actor, DateTimeOffset now)
    {
        var seller = Payment.Bill.Seller;
        seller.Changes.Add(new ChangeEntry
        {
            Seller = seller,
            Actor = actor,
            RecordKind = ChangeRecordKind.Refund,
            RecordId = PublicId,
            After = JsonSerializer.Serialize(new
            {
                payment = Payment.PublicId,
                amount = Amount,
                currency = Payment.Bill.Currency,
                kind = Kind.ToString()
            }),
            At = now
        });
    }

    /// <summary>The company's id, as soon as it is known.</summary>
    public void Reference(string? companyReference) => CompanyReference ??= companyReference;

    /// <returns><see langword="true" /> when the refund was Pending and is now Succeeded.</returns>
    public bool Succeed(DateTimeOffset now)
    {
        if (State != RefundState.Pending)
        {
            return false;
        }

        State = RefundState.Succeeded;
        SettledAt = now;

        return true;
    }

    /// <summary>
    ///     A company can fail a refund after reporting it succeeded, as Stripe does when the bank returns it; a failed
    ///     refund stays failed.
    /// </summary>
    /// <returns><see langword="true" /> when the refund was not Failed and now is.</returns>
    public bool Fail(DateTimeOffset now)
    {
        if (State == RefundState.Failed)
        {
            return false;
        }

        State = RefundState.Failed;
        SettledAt = now;

        return true;
    }
}
