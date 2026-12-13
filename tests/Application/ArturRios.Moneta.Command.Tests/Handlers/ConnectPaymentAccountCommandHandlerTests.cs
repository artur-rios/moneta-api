using System.Text.Json;
using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class ConnectPaymentAccountCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<PaymentAccount, long> _accounts = new();
    private readonly TestGatewayFactory _factory = new();
    private readonly TestConnections _connections = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private TestModes _modes = new();

    public ConnectPaymentAccountCommandHandlerTests() =>
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ConnectPaymentAccountCommandHandler Handler(TestGatewayFactory? factory = null) =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), new TestCatalog(factory ?? _factory),
            _accounts, new PaymentCredentialCheck(_modes, new TestProtector()), _connections, new TestAddresses(), _clock);

    private async Task MemberAsync(MemberRole role = MemberRole.Owner)
    {
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role,
            _clock.GetUtcNow()), Token);
    }

    private ConnectPaymentAccountCommand Command(string? company = "fake", string? account = "acct_1",
        string? apiKey = "test_secret_4242") => new()
        {
            Company = company,
            Credentials = new Dictionary<string, string?>
            {
                [FakePaymentGatewayFactory.AccountField] = account,
                [TestGatewayFactory.ApiKeyField] = apiKey,
                ["unasked"] = "dropped"
            },
            SellerId = _seller.PublicId,
            ActingIdentityId = _person
        };

    [UnitFact]
    public async Task GivenAnOwner_WhenTheyConnectAnAccountTheCompanyAccepts_ThenItIsStoredEncryptedAndShownByItsLastFour()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Handler().HandleAsync(Command(), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([PaymentAccountMessages.Connected], result.Messages);
        var account = Assert.Single(_connections.Accounts);
        Assert.Equal("fake", account.Company);
        Assert.Equal(3, account.KeyVersion);
        var stored = JsonSerializer.Deserialize<Dictionary<string, string>>(new TestProtector().Unprotect(account.Credentials))!;
        Assert.Equal(new Dictionary<string, string>
        {
            [FakePaymentGatewayFactory.AccountField] = "acct_1",
            [TestGatewayFactory.ApiKeyField] = "test_secret_4242"
        }, stored);
        Assert.DoesNotContain("test_secret", account.Credentials);
        Assert.Equal([PaymentMethodKind.Card], account.Methods);
        Assert.Equal(["BRL", "USD"], account.Currencies);
        Assert.Equal(2, _connections.Entries.Count);
        Assert.Equal(_person, Assert.Single(_seller.Changes).Actor);

        var output = result.Data!;
        Assert.Equal(account.PublicId, output.Id);
        Assert.Equal(new Uri($"https://moneta-api.test/webhooks/fake/{account.PublicId}"), output.NotificationAddress);
        Assert.Collection(output.Credentials,
            hint => Assert.Equal(("account", "Account", false, "acct_1"), (hint.Name, hint.Label, hint.Secret, hint.Shown)),
            hint => Assert.Equal(("api_key", "Secret key", true, "4242"), (hint.Name, hint.Label, hint.Secret, hint.Shown)));
        Assert.Equal(GatewayOperations.CheckCredentials, Assert.Single(_factory.Gateway("acct_1").Calls).Operation);
    }

    [UnitTheory]
    [InlineData(MemberRole.Admin)]
    [InlineData(MemberRole.Viewer)]
    public async Task GivenAnAdminOrViewer_WhenTheyConnectAnAccount_ThenTheyAreRefused(MemberRole role)
    {
        // Given
        await MemberAsync(role);

        // When
        var result = await Handler().HandleAsync(Command(), Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], result.Errors);
        Assert.Empty(_connections.Accounts);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenItsOwnerConnectsAnAccount_ThenTheyAreRefused()
    {
        // Given
        _seller.State = SellerState.Suspended;
        await MemberAsync();

        // When
        var result = await Handler().HandleAsync(Command(), Token);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], result.Errors);
    }

    [UnitTheory]
    [InlineData(null, PaymentAccountMessages.CompanyRequired)]
    [InlineData(" ", PaymentAccountMessages.CompanyRequired)]
    [InlineData("pagarme", PaymentAccountMessages.CompanyUnknown)]
    public async Task GivenNoOrAnUnknownCompany_WhenAnOwnerConnects_ThenItIsRefused(string? company, string error)
    {
        // Given
        await MemberAsync();

        // When
        var result = await Handler().HandleAsync(Command(company), Token);

        // Then
        Assert.Equal([error], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnActiveAccountAtTheCompany_WhenAnOwnerConnectsAnother_ThenItIsAConflictAndNothingIsChecked()
    {
        // Given
        await MemberAsync();
        await _accounts.CreateAsync(PaymentAccount.Connect(_seller, "fake", "v3:x", 3,
            new Dictionary<string, string>(), [PaymentMethodKind.Card], ["BRL"], _person, _clock.GetUtcNow()), Token);

        // When
        var result = await Handler().HandleAsync(Command(account: "acct_2"), Token);

        // Then
        Assert.Equal([PaymentAccountMessages.CompanyTaken], result.Errors);
        Assert.Empty(_factory.Gateway("acct_2").Calls);
    }

    [UnitFact]
    public async Task GivenARemovedAccountAtTheCompany_WhenAnOwnerConnectsAgain_ThenItIsConnected()
    {
        // Given
        await MemberAsync();
        var removed = PaymentAccount.Connect(_seller, "fake", "v3:x", 3, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, _clock.GetUtcNow());
        removed.State = PaymentAccountState.Removed;
        await _accounts.CreateAsync(removed, Token);

        // When
        var result = await Handler().HandleAsync(Command(), Token);

        // Then
        Assert.True(result.Success);
    }

    [UnitFact]
    public async Task GivenAnotherRequestConnectedTheCompanyFirst_WhenTheConnectionIsSaved_ThenItIsAConflict()
    {
        // Given
        await MemberAsync();
        _connections.LoseTheRace = true;

        // When
        var result = await Handler().HandleAsync(Command(), Token);

        // Then
        Assert.Equal([PaymentAccountMessages.CompanyTaken], result.Errors);
    }

    [UnitFact]
    public async Task GivenMissingCredentials_WhenAnOwnerConnects_ThenEachIsNamedAndNothingIsChecked()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Handler().HandleAsync(Command(account: " ", apiKey: null), Token);

        // Then
        Assert.Equal(["Account is required.", "Secret key is required."], result.Errors);
        Assert.Empty(_connections.Accounts);
    }

    [UnitFact]
    public async Task GivenCredentialsTheCompanysPackageFindsMalformed_WhenAnOwnerConnects_ThenItsMessageIsTheError()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Handler().HandleAsync(Command(apiKey: "bad key"), Token);

        // Then
        Assert.Equal(["The credential api_key is invalid: expected a key."], result.Errors);
    }

    [UnitTheory]
    [InlineData(false, "live_secret_4242", PaymentAccountMessages.LiveCredentialsOutsideProduction)]
    [InlineData(true, "test_secret_4242", PaymentAccountMessages.SandboxCredentialsInProduction)]
    public async Task GivenCredentialsOfTheWrongMode_WhenAnOwnerConnects_ThenTheyAreRefusedUnchecked(bool production,
        string apiKey, string error)
    {
        // Given
        await MemberAsync();
        _modes = new TestModes(production);

        // When
        var result = await Handler().HandleAsync(Command(apiKey: apiKey), Token);

        // Then
        Assert.Equal([error], result.Errors);
        Assert.Empty(_factory.Gateway("acct_1").Calls);
    }

    [UnitTheory]
    [InlineData(true, "live_secret_4242")]
    [InlineData(false, "plain_secret_4242")]
    public async Task GivenCredentialsOfTheRightOrAnUnknownMode_WhenAnOwnerConnects_ThenTheyAreChecked(bool production,
        string apiKey)
    {
        // Given
        await MemberAsync();
        _modes = new TestModes(production);

        // When
        var result = await Handler().HandleAsync(Command(apiKey: apiKey), Token);

        // Then
        Assert.True(result.Success);
    }

    [UnitFact]
    public async Task GivenTheCompanyRejectsTheCredentials_WhenAnOwnerConnects_ThenNothingIsSaved()
    {
        // Given
        await MemberAsync();
        _factory.Gateway("acct_1").Script(GatewayOperations.CheckCredentials,
            GatewayResult<bool>.Declined("authentication_required"));

        // When
        var result = await Handler().HandleAsync(Command(), Token);

        // Then
        Assert.Equal([PaymentAccountMessages.CredentialsRejected], result.Errors);
        Assert.Empty(_connections.Accounts);
        Assert.Empty(_seller.Changes);
    }

    [UnitFact]
    public async Task GivenTheCompanyCannotBeReached_WhenAnOwnerConnects_ThenNothingIsSaved()
    {
        // Given
        await MemberAsync();
        _factory.Gateway("acct_1").Script(GatewayOperations.CheckCredentials,
            GatewayResult<bool>.Unavailable("timeout", outcomeUnknown: false));

        // When
        var result = await Handler().HandleAsync(Command(), Token);

        // Then
        Assert.Equal([PaymentAccountMessages.CompanyUnavailable], result.Errors);
        Assert.Empty(_connections.Accounts);
    }

    [UnitFact]
    public async Task GivenAnAccountThatChargesNeitherBrlNorUsd_WhenAnOwnerConnects_ThenNothingIsSaved()
    {
        // Given
        await MemberAsync();
        var euros = new TestGatewayFactory(currencies: ["EUR"]);

        // When
        var result = await Handler(euros).HandleAsync(Command(), Token);

        // Then
        Assert.Equal([PaymentAccountMessages.NothingToServe], result.Errors);
        Assert.Empty(_connections.Accounts);
    }

    [UnitFact]
    public async Task GivenAnAccountThatChargesUsdAndEur_WhenAnOwnerConnects_ThenOnlyUsdIsServed()
    {
        // Given
        await MemberAsync();
        var mixed = new TestGatewayFactory(currencies: ["EUR", "USD"]);

        // When
        var result = await Handler(mixed).HandleAsync(Command(), Token);

        // Then
        Assert.Equal(["USD"], result.Data!.Currencies);
        Assert.Equal((PaymentMethodKind.Card, "USD", 1),
            Assert.Single(_connections.Entries) is var entry ? (entry.Method, entry.Currency, entry.Position) : default);
    }
}
