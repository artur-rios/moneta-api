using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Secrets;

namespace ArturRios.Moneta.Command.Tests.Support;

/// <summary>
///     A company whose accounts need a public <c>account</c> and a secret <c>api_key</c>, over
///     <see cref="FakePaymentGatewayFactory" />: the same <c>account</c> gives back the same fake to script.
/// </summary>
public sealed class TestGatewayFactory(string company = "fake", IEnumerable<string>? currencies = null)
    : IPaymentGatewayFactory
{
    public const string ApiKeyField = "api_key";

    private readonly FakePaymentGatewayFactory _fakes = new(company, currencies);

    public string Company => company;

    public IReadOnlyList<GatewayCredentialField> CredentialFields { get; } =
    [
        new(FakePaymentGatewayFactory.AccountField, "Account", isSecret: false),
        new(ApiKeyField, "Secret key", isSecret: true)
    ];

    public GatewayResult<IPaymentGateway> Create(IReadOnlyDictionary<string, string> credentials) =>
        credentials.TryGetValue(ApiKeyField, out var key) && key.StartsWith("bad", StringComparison.Ordinal)
            ? GatewayResult<IPaymentGateway>.Declined(GatewayErrorCodes.CredentialsInvalid,
                "The credential api_key is invalid: expected a key.")
            : _fakes.Create(credentials);

    /// <summary>The fake the factory gives for <paramref name="account" />.</summary>
    public FakePaymentGateway Gateway(string account) =>
        (FakePaymentGateway)_fakes.Create(new Dictionary<string, string>
        {
            [FakePaymentGatewayFactory.AccountField] = account
        }).Value!;
}

public sealed class TestCatalog(params IPaymentGatewayFactory[] factories) : IPaymentGatewayCatalog
{
    public IReadOnlyList<string> Companies => [.. factories.Select(factory => factory.Company)];

    public IPaymentGatewayFactory? Find(string company) => factories.FirstOrDefault(factory => factory.Company == company);
}

/// <summary>Reversible and recognisable: <c>v3:</c> and the value reversed.</summary>
public sealed class TestProtector : ISecretProtector
{
    public int CurrentVersion => 3;

    public string Protect(string secret) => $"v3:{new string([.. secret.Reverse()])}";

    public string Unprotect(string stored) => new([.. stored[3..].Reverse()]);

    public bool IsCurrent(string stored) => stored.StartsWith("v3:", StringComparison.Ordinal);
}

/// <summary>Keeps what it connects, and refuses the next connection when told another request won.</summary>
public sealed class TestConnections : IPaymentAccountConnections
{
    public List<PaymentAccount> Accounts { get; } = [];

    public List<PaymentOrderEntry> Entries { get; } = [];

    public bool LoseTheRace { get; set; }

    public Task<PaymentAccountConnection> ConnectAsync(PaymentAccount account, CancellationToken cancellationToken)
    {
        if (LoseTheRace)
        {
            return Task.FromResult(PaymentAccountConnection.CompanyTaken);
        }

        Accounts.Add(account);
        Entries.AddRange(PaymentOrders.Append(account,
            [.. Entries.Where(entry => entry.PaymentAccount.SellerId == account.SellerId)]));

        return Task.FromResult(PaymentAccountConnection.Connected);
    }

    /// <summary>When set, the account is gone by the time it is changed, as if removed meanwhile.</summary>
    public bool Vanished { get; set; }

    public Task<bool> ChangeAsync(Seller seller, Guid accountId, Action<PaymentAccount> change,
        CancellationToken cancellationToken)
    {
        var account = Accounts.SingleOrDefault(x => x.PublicId == accountId && x.State == PaymentAccountState.Active);

        if (Vanished || account is null)
        {
            return Task.FromResult(false);
        }

        change(account);

        return Task.FromResult(true);
    }
}

/// <summary>Reads <c>live_</c> and <c>test_</c> prefixes of <c>api_key</c>.</summary>
public sealed class TestModes(bool production = false) : IPaymentCredentialModes
{
    public bool Production => production;

    public PaymentCredentialMode ModeOf(string company, IReadOnlyDictionary<string, string> credentials) =>
        credentials.GetValueOrDefault(TestGatewayFactory.ApiKeyField) switch
        {
            { } key when key.StartsWith("live_", StringComparison.Ordinal) => PaymentCredentialMode.Live,
            { } key when key.StartsWith("test_", StringComparison.Ordinal) => PaymentCredentialMode.Sandbox,
            _ => PaymentCredentialMode.Unknown
        };
}

public sealed class TestAddresses : IPaymentNotificationAddresses
{
    public Uri For(PaymentAccount account) =>
        new($"https://moneta-api.test/webhooks/{account.Company}/{account.PublicId}");
}

/// <summary>Keeps the orders it is given, or answers <see cref="PaymentOrderReplacement.Stale" />.</summary>
public sealed class TestOrders : IPaymentOrders
{
    public List<PaymentOrderChange> Saved { get; } = [];

    public bool Stale { get; set; }

    public Task<PaymentOrderReplacement> ReplaceAsync(Seller seller, IReadOnlyList<PaymentOrderChange> orders,
        Guid actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (Stale)
        {
            return Task.FromResult(PaymentOrderReplacement.Stale);
        }

        Saved.AddRange(orders);

        return Task.FromResult(PaymentOrderReplacement.Saved);
    }
}
