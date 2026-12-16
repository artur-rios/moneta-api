using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A chargeback a company reports on a payment (System Requirements Document §4.12), at most one per payment, found
///     again by the company's own dispute id (FR-RF-09).
/// </summary>
public class Dispute : Entity<long>
{
    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long PaymentId { get; init; }

    public Payment Payment { get; init; } = null!;

    /// <summary>The company's dispute id, such as Stripe's <c>du_…</c>.</summary>
    public string CompanyReference { get; init; } = string.Empty;

    /// <summary>The payment's amount: the gateway's notification does not carry the disputed amount.</summary>
    public long Amount { get; init; }

    public string? Reason { get; init; }

    public DateTimeOffset? AnswerBy { get; init; }

    public DisputeState State { get; private set; }

    /// <summary>Where the seller answers it at the company (FR-RF-13), when Moneta knows the company's address.</summary>
    public string? CompanyUrl { get; init; }

    public DateTimeOffset OpenedAt { get; init; }

    public DateTimeOffset? ClosedAt { get; private set; }

    /// <summary>The dispute <paramref name="companyReference" /> on <paramref name="payment" />, Open.</summary>
    public static Dispute Open(Payment payment, string companyReference, DateTimeOffset now)
    {
        var dispute = new Dispute
        {
            Payment = payment,
            CompanyReference = companyReference,
            Amount = payment.Amount,
            State = DisputeState.Open,
            CompanyUrl = payment.PaymentAccount is { } account ? AnswerUrl(account, companyReference) : null,
            OpenedAt = now
        };
        payment.Dispute = dispute;

        return dispute;
    }

    /// <summary>The company's outcome: Won when the seller keeps the money, else Lost. A closed dispute stays closed.</summary>
    /// <returns><see langword="true" /> when it was Open and now is closed.</returns>
    public bool Close(bool won, DateTimeOffset now)
    {
        if (State != DisputeState.Open)
        {
            return false;
        }

        State = won ? DisputeState.Won : DisputeState.Lost;
        ClosedAt = now;

        return true;
    }

    /// <summary>
    ///     Stripe's dashboard page for the dispute, in test mode when the account's publishable key is a test one; no
    ///     address for another company.
    /// </summary>
    private static string? AnswerUrl(PaymentAccount account, string companyReference)
    {
        if (account.Company != "stripe")
        {
            return null;
        }

        var test = account.CredentialHints.TryGetValue("publishable_key", out var key) &&
                   key.StartsWith("pk_test_", StringComparison.Ordinal);

        return $"https://dashboard.stripe.com/{(test ? "test/" : "")}disputes/{Uri.EscapeDataString(companyReference)}";
    }
}
