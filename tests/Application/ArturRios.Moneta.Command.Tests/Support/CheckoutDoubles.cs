using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.RateLimiting;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Command.Tests.Support;

/// <summary>Runs the work with no database: the in-memory repositories keep what each step saved.</summary>
public sealed class TestTransactions : ITransactions
{
    public Task<bool> RunAsync(Func<Task<bool>> work, CancellationToken cancellationToken) => work();
}

/// <summary>Transactions that never commit, as when a concurrent change wins.</summary>
public sealed class FailedTransactions : ITransactions
{
    public Task<bool> RunAsync(Func<Task<bool>> work, CancellationToken cancellationToken) => Task.FromResult(false);
}

/// <summary>
///     One fake gateway for every account, or one per account by its id; an account in <see cref="Broken" /> has none,
///     as when its credentials cannot be read.
/// </summary>
public sealed class AccountGateways(FakePaymentGateway? shared = null) : IPaymentGateways
{
    private readonly Dictionary<long, FakePaymentGateway> _byAccount = [];

    public HashSet<long> Broken { get; } = [];

    /// <summary>The account's own fake, created the first time it is asked for.</summary>
    public FakePaymentGateway For(PaymentAccount account)
    {
        if (shared is not null)
        {
            return shared;
        }

        if (!_byAccount.TryGetValue(account.Id, out var gateway))
        {
            _byAccount[account.Id] = gateway = new FakePaymentGateway(account.Company, ["BRL", "USD"]);
        }

        return gateway;
    }

    public IPaymentGateway? Gateway(PaymentAccount account) => Broken.Contains(account.Id) ? null : For(account);

    public ICardGateway? CardGateway(PaymentAccount account) => Gateway(account) as ICardGateway;
}

/// <summary>Records each event instead of queuing it.</summary>
public sealed class RecordingEvents : IEventRecorder
{
    public List<(string Type, object Data)> Recorded { get; } = [];

    public IReadOnlyList<string> Types => [.. Recorded.Select(x => x.Type)];

    public Task<Event> RecordAsync(Seller seller, string type, object data, CancellationToken cancellationToken)
    {
        Recorded.Add((type, data));

        return Task.FromResult(Event.Record(seller, type, data, DateTimeOffset.UnixEpoch));
    }
}

public sealed class TestLinks : IUiLinks
{
    public Uri Invitation(string token) => throw new NotSupportedException();

    public Uri Checkout(Guid checkoutId) => new($"https://ui.example.com/checkout/{checkoutId}");

    public Uri Bill(Guid billId) => new($"https://ui.example.com/bills/{billId}");

    public Uri CustomerAreaLink(string token, Guid sellerId) =>
        new($"https://ui.example.com/customer-area/link/{token}?seller={sellerId}");
}

/// <summary>UC-31's setups with none waiting, for tests of other notifications.</summary>
public static class TestSetups
{
    public static MethodSetups None(IPaymentGateways gateways, TimeProvider clock) => new(
        new AsyncFakeRepository<MethodSetup, long>(), new AsyncFakeRepository<PaymentMethod, long>(),
        new AsyncFakeRepository<Subscription, long>(), new AsyncFakeRepository<PaymentOrderEntry, long>(), gateways,
        new TestTransactions(), clock);

    /// <summary>UC-32's removals, with no saved method to apply a notification to.</summary>
    public static MethodRemovals NoRemovals(IPaymentGateways gateways, TimeProvider clock) => new(
        new AsyncFakeRepository<PaymentMethod, long>(), new AsyncFakeRepository<Subscription, long>(), gateways,
        new TestTransactions(), clock);

    /// <summary>UC-31 AF-11's card updates, with no saved method to apply a notification to.</summary>
    public static MethodUpdates NoUpdates(IPaymentGateways gateways, TimeProvider clock) => new(
        new AsyncFakeRepository<PaymentMethod, long>(), gateways, NoRemovals(gateways, clock));

    /// <summary>UC-34's refunds, with no refund to apply a notification to.</summary>
    public static Refunds NoRefunds(IPaymentGateways gateways, TimeProvider clock) => new(
        new AsyncFakeRepository<Payment, long>(), new AsyncFakeRepository<Refund, long>(),
        new AsyncFakeRepository<OutgoingEmail, long>(), new RecordingOutbox(), gateways, new RecordingEvents(),
        new TestTransactions(), clock);

    public static Disputes NoDisputes(TimeProvider clock) => new(new AsyncFakeRepository<Payment, long>(),
        new AsyncFakeRepository<Dispute, long>(), new AsyncFakeRepository<Subscription, long>(),
        new AsyncFakeRepository<Member, long>(), new AsyncFakeRepository<OutgoingEmail, long>(), new RecordingOutbox(),
        new RecordingEvents(), new TestTransactions(), clock);
}

/// <summary>A per-target budget that is either open or spent, recording each request.</summary>
public sealed class FakeTargetLimiter : ITargetRateLimiter
{
    public List<(string Scope, string Target)> Acquired { get; } = [];

    public bool Spent { get; set; }

    public TimeSpan Window => TimeSpan.FromMinutes(15);

    public bool TryAcquire(string scope, string target)
    {
        Acquired.Add((scope, target));

        return !Spent;
    }
}
