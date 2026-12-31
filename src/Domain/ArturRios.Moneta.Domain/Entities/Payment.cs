using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     One attempt to pay a bill at a company (System Requirements Document §4.11). It is written before the company is
///     called, with the idempotency key sent to it (FR-GW-06). A manual Pix payment (UC-24) is at no company: it is
///     Pending from the moment the customer is shown the seller's BR Code until a member confirms or rejects it
///     (FR-CK-20, BR-15), and <see cref="CompanyReference" /> holds the reference that code carries.
/// </summary>
public class Payment : Entity<long>
{
    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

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

    /// <summary>Manual Pix only: the member who confirmed or rejected it (FR-CK-20).</summary>
    public Guid? ConfirmedBy { get; private set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? SettledAt { get; private set; }

    /// <summary>
    ///     Set when the payment succeeded for a checkout that had already expired or been canceled: it is refunded in
    ///     full automatically (FR-CK-30), unless it is a manual Pix payment, which the seller returns outside Moneta
    ///     (FR-CK-31, FR-RF-14).
    /// </summary>
    public DateTimeOffset? RefundDueAt { get; private set; }

    public bool IsManualPix => Method == PaymentKind.ManualPix;

    /// <summary>
    ///     FR-CK-31: a manual Pix payment confirmed after its checkout ended, which paid for nothing: the seller has the
    ///     money and must return it outside Moneta, for as long as no refund of it is recorded.
    /// </summary>
    public bool ReturnOutsideMoneta => IsManualPix && RefundDueAt is not null && Refundable > 0;

    /// <summary>Its refunds, failed ones included (§4.12).</summary>
    public List<Refund> Refunds { get; init; } = [];

    /// <summary>Its dispute, when its company reported one (FR-RF-09).</summary>
    public Dispute? Dispute { get; internal set; }

    /// <summary>Whether a dispute of it awaits its outcome (FR-RF-02).</summary>
    public bool HasOpenDispute => Dispute is { State: DisputeState.Open };

    /// <summary>What remains to refund: nothing unless it succeeded, and less every refund not failed (FR-RF-05).</summary>
    public long Refundable => State == PaymentState.Succeeded
        ? Amount - Refunds.Where(x => x.State != RefundState.Failed).Sum(x => x.Amount)
        : 0;

    /// <summary>How long after a payment the customer may have it refunded automatically (FR-RF-01, BR-40).</summary>
    public static readonly TimeSpan CustomerRefundWindow = TimeSpan.FromDays(7);

    /// <summary>
    ///     UC-33: a payment that succeeded and has neither a refund nor a dispute is refunded on the customer's request
    ///     within 7 days of its payment, when a company took it; otherwise the customer asks the seller. Null when there
    ///     is nothing to refund, or a refund or a dispute of it exists (AF-02, AF-03).
    /// </summary>
    public CustomerRefundOption? CustomerRefund(DateTimeOffset now)
    {
        if (State != PaymentState.Succeeded || SettledAt is not { } settled || Dispute is not null ||
            Refunds.Any(x => x.State != RefundState.Failed))
        {
            return null;
        }

        return (PaymentAccountId is null && PaymentAccount is null) || now - settled >= CustomerRefundWindow
            ? CustomerRefundOption.AskSeller
            : CustomerRefundOption.Automatic;
    }

    /// <summary>How long after a Pix payment its company still refunds it (FR-RF-06).</summary>
    public static readonly TimeSpan PixRefundLimit = TimeSpan.FromDays(90);

    /// <summary>Whether its company's time limit for a refund has passed: 90 days for Pix (FR-RF-06).</summary>
    public bool PastRefundLimit(DateTimeOffset now) =>
        Method is PaymentKind.Pix && SettledAt is { } settled && now - settled > PixRefundLimit;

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

    /// <summary>
    ///     UC-24 step 3: the customer chose manual Pix on a checkout. Pending, at no account, with a key of its own and
    ///     the <paramref name="reference" /> its BR Code carries, by which the seller finds the money in their bank.
    /// </summary>
    public static Payment ByManualPix(Bill bill, string reference, DateTimeOffset now) => new()
    {
        Bill = bill,
        Method = PaymentKind.ManualPix,
        CompanyReference = reference,
        IdempotencyKey = Guid.NewGuid(),
        Amount = bill.Total,
        State = PaymentState.Pending,
        Attempt = 1,
        CreatedAt = now
    };

    /// <summary>UC-24 AF-02: why a manual Pix payment failed: the seller did not find the money.</summary>
    public const string RejectedReason = "manual_pix_rejected";

    /// <summary>UC-24 step 7: <paramref name="member" /> found the money in the seller's bank account.</summary>
    public void Confirm(Guid member, DateTimeOffset now)
    {
        Succeed(null, now);
        ConfirmedBy = member;
    }

    /// <summary>
    ///     UC-24 AF-06 (FR-CK-31): <paramref name="member" /> found the money after the checkout expired or was
    ///     canceled. The confirmation is recorded and the money is owed back, by the seller, outside Moneta.
    /// </summary>
    public void ConfirmLate(Guid member, DateTimeOffset now)
    {
        SucceedLate(null, now);
        ConfirmedBy = member;
    }

    /// <summary>UC-24 AF-02: <paramref name="member" /> did not find the money.</summary>
    public void Reject(Guid member, DateTimeOffset now)
    {
        State = PaymentState.Failed;
        FailureReason = RejectedReason;
        SettledAt = now;
        ConfirmedBy = member;
    }

    /// <summary>
    ///     A member's confirmation or rejection of a manual Pix payment in the seller's change history (FR-RP-04), once
    ///     it is made.
    /// </summary>
    public void RecordSettlement(Guid actor, DateTimeOffset now)
    {
        var seller = Bill.Seller;
        seller.Changes.Add(new ChangeEntry
        {
            Seller = seller,
            Actor = actor,
            RecordKind = ChangeRecordKind.ManualPixPayment,
            RecordId = PublicId,
            Before = JsonSerializer.Serialize(new { state = PaymentState.Pending.ToString() }, s_json),
            After = JsonSerializer.Serialize(new
            {
                state = State.ToString(),
                amount = Amount,
                currency = Bill.Currency,
                reference = CompanyReference,
                returnOutsideMoneta = ReturnOutsideMoneta
            }, s_json),
            At = now
        });
    }

    /// <summary>UC-30: the attempt number of a payment the customer makes themselves, which is never a retry.</summary>
    public const int CustomerAttempt = 0;

    /// <summary>UC-30: why a customer's payment whose bank step they never took was given up.</summary>
    public const string AbandonedReason = "customer_abandoned";

    /// <summary>UC-30: the customer pays a bill with a card typed into the company's fields, at <paramref name="account" />.</summary>
    public static Payment ByCustomer(Bill bill, PaymentAccount account, Guid idempotencyKey, DateTimeOffset now) =>
        new()
        {
            Bill = bill,
            PaymentAccount = account,
            Method = PaymentKind.Card,
            IdempotencyKey = idempotencyKey,
            Amount = bill.Total,
            State = PaymentState.Pending,
            Attempt = CustomerAttempt,
            CreatedAt = now
        };

    /// <summary>UC-30: the customer pays a bill with one of their saved methods.</summary>
    public static Payment ByCustomer(Bill bill, PaymentMethod method, DateTimeOffset now) =>
        Charge(bill, method, CustomerAttempt, now);

    public bool ByTheCustomer => Attempt == CustomerAttempt;

    /// <summary>Given up: the customer never took their bank's step. The company may still confirm it late.</summary>
    public bool Abandoned => State == PaymentState.Failed && FailureReason == AbandonedReason;

    public void Abandon(DateTimeOffset now) => Fail(PaymentFailureKind.Decline, AbandonedReason, null, now);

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
