using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     One attempt to pay a bill at a company (System Requirements Document §4.11). It is written before the company is
///     called, with the idempotency key sent to it (FR-GW-06).
/// </summary>
public class Payment : Entity<long>
{
    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long BillId { get; init; }

    public Bill Bill { get; init; } = null!;

    public long? PaymentAccountId { get; init; }

    public PaymentAccount? PaymentAccount { get; init; }

    public PaymentKind Method { get; init; }

    public long? PaymentMethodId { get; private set; }

    public PaymentMethod? PaymentMethod { get; private set; }

    public string? CompanyReference { get; private set; }

    public Guid IdempotencyKey { get; init; }

    public long Amount { get; init; }

    public PaymentState State { get; private set; }

    public PaymentFailureKind? FailureKind { get; private set; }

    public string? FailureReason { get; private set; }

    public int Attempt { get; init; }

    public Guid? ConfirmedBy { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? SettledAt { get; private set; }

    /// <summary>
    ///     Set when the payment succeeded for a checkout that had already expired or been canceled: it is refunded in
    ///     full automatically (FR-CK-30).
    /// </summary>
    public DateTimeOffset? RefundDueAt { get; private set; }

    public static Payment Start(Bill bill, PaymentAccount account, Guid idempotencyKey, DateTimeOffset now) => new()
    {
        Bill = bill,
        PaymentAccount = account,
        Method = PaymentKind.Card,
        IdempotencyKey = idempotencyKey,
        Amount = bill.Total,
        State = PaymentState.Pending,
        Attempt = 1,
        CreatedAt = now
    };

    /// <summary>
    ///     UC-26 step 3: a saved method charged for a bill, at the account that saved it (FR-PM-06), with a key of its
    ///     own; <paramref name="attempt" /> counts the retries (FR-SB-11).
    /// </summary>
    public static Payment Charge(Bill bill, PaymentMethod method, int attempt, DateTimeOffset now) => new()
    {
        Bill = bill,
        PaymentAccount = method.PaymentAccount,
        PaymentMethod = method,
        Method = PaymentKind.Card,
        IdempotencyKey = Guid.NewGuid(),
        Amount = bill.Total,
        State = PaymentState.Pending,
        Attempt = attempt,
        CreatedAt = now
    };

    /// <summary>The company's identifier, as soon as it is known, even before the payment settles.</summary>
    public void Reference(string? companyReference) => CompanyReference ??= companyReference;

    public void Succeed(string? companyReference, DateTimeOffset now, PaymentMethod? method = null)
    {
        Reference(companyReference);
        PaymentMethod = method ?? PaymentMethod;
        State = PaymentState.Succeeded;
        SettledAt = now;
    }

    /// <summary>UC-25 AF-06: the company confirmed it after its checkout ended, so it is owed back (FR-CK-30).</summary>
    public void SucceedLate(string? companyReference, DateTimeOffset now)
    {
        Succeed(companyReference, now);
        RefundDueAt = now;
    }

    public void Fail(PaymentFailureKind kind, string? reason, string? companyReference, DateTimeOffset now)
    {
        Reference(companyReference);
        State = PaymentState.Failed;
        FailureKind = kind;
        FailureReason = reason;
        SettledAt = now;
    }
}
