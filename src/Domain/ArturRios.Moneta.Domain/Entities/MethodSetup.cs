using ArturRios.Data.Relational.Core.Entities;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     UC-31: a card a customer adds for one of their subscriptions, in its currency, typed into the company's fields at
///     the first account of the seller's card order that has not failed it (FR-PM-01). It keeps the current attempt, the
///     confirmation awaiting the bank's step (FR-GW-17), and, once complete, the card saved.
/// </summary>
public class MethodSetup : Entity<long>
{
    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long CustomerId { get; init; }

    public Customer Customer { get; init; } = null!;

    public long SubscriptionId { get; init; }

    public Subscription Subscription { get; init; } = null!;

    /// <summary>The subscription's currency: the card is saved to pay in it (BR-55).</summary>
    public string Currency { get; init; } = string.Empty;

    /// <summary>The account whose card fields the current attempt shows.</summary>
    public long? PaymentAccountId { get; private set; }

    public PaymentAccount? PaymentAccount { get; private set; }

    /// <summary>The current attempt's idempotency key, sent to the company (FR-GW-06).</summary>
    public Guid? AttemptKey { get; private set; }

    /// <summary>The current attempt's confirmation, while the customer's bank asks them (FR-GW-17).</summary>
    public string? ConfirmationId { get; private set; }

    /// <summary>AF-01: the accounts that failed this setup without acting.</summary>
    public List<long> FailedAccountIds { get; private set; } = [];

    public long? PaymentMethodId { get; private set; }

    /// <summary>The card saved, once the company confirmed it.</summary>
    public PaymentMethod? PaymentMethod { get; private set; }

    public DateTimeOffset CreatedAt { get; init; }

    public bool Saved => PaymentMethod is not null;

    public static MethodSetup Start(Subscription subscription, DateTimeOffset now) => new()
    {
        Customer = subscription.Customer,
        Subscription = subscription,
        Currency = subscription.Currency,
        CreatedAt = now
    };

    public void StartAttempt(PaymentAccount account, Guid key)
    {
        PaymentAccount = account;
        PaymentAccountId = account.Id;
        AttemptKey = key;
        ConfirmationId = null;
    }

    /// <summary>AF-09: the customer's bank asks them to confirm the card.</summary>
    public void AwaitConfirmation(string confirmationId) => ConfirmationId = confirmationId;

    public bool FailedAt(PaymentAccount account) => FailedAccountIds.Contains(account.Id);

    /// <summary>AF-01: <paramref name="account" /> failed without acting; the next attempt goes to the next account.</summary>
    public void AccountFailed(PaymentAccount account)
    {
        if (!FailedAt(account))
        {
            FailedAccountIds = [.. FailedAccountIds, account.Id];
        }
    }

    /// <summary>The current attempt is over: the card fields are loaded again before the next.</summary>
    public void Release()
    {
        PaymentAccount = null;
        PaymentAccountId = null;
        AttemptKey = null;
        ConfirmationId = null;
    }

    /// <summary>Step 5: the company confirmed the card, which is now saved.</summary>
    public void Save(PaymentMethod method)
    {
        PaymentMethod = method;
        PaymentMethodId = method.Id;
        ConfirmationId = null;
    }
}
