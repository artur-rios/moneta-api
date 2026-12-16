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

public class PaymentAccountChangeCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<PaymentAccount, long> _accounts = new();
    private readonly TestGatewayFactory _factory = new();
    private readonly TestConnections _connections = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly PaymentAccount _account;

    public PaymentAccountChangeCommandHandlerTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        _account = Connected(_seller);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private PaymentAccount Connected(Seller seller)
    {
        var account = PaymentAccount.Connect(seller, "fake", "v3:old", 3,
            new Dictionary<string, string> { ["api_key"] = "1111" }, [PaymentMethodKind.Card], ["BRL", "USD"],
            _person, _clock.GetUtcNow().AddDays(-1));
        _accounts.CreateAsync(account, Token).GetAwaiter().GetResult();
        _connections.Accounts.Add(account);

        return account;
    }

    private SellerAccess Access() => new(_members, new AsyncFakeRepository<FormerMember, long>());

    private ReplacePaymentCredentialsCommandHandler Replacer(params IPaymentGatewayFactory[] factories) =>
        new(Access(), new TestCatalog(factories.Length > 0 ? factories : [_factory]), _accounts,
            new PaymentCredentialCheck(new TestModes(), new TestProtector()), _connections, new TestAddresses(),
            _clock);

    private RemovePaymentAccountCommandHandler Remover() =>
        new(Access(), new TestCatalog(_factory), _accounts, _connections, new TestAddresses(), _clock);

    private async Task MemberAsync(MemberRole role = MemberRole.Owner) =>
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role,
            _clock.GetUtcNow()), Token);

    private ReplacePaymentCredentialsCommand Replace(Guid? account = null, string? apiKey = "test_secret_9999") => new()
    {
        Credentials = new Dictionary<string, string?>
        {
            [FakePaymentGatewayFactory.AccountField] = "acct_2",
            [TestGatewayFactory.ApiKeyField] = apiKey
        },
        SellerId = _seller.PublicId,
        AccountId = account ?? _account.PublicId,
        ActingIdentityId = _person
    };

    private RemovePaymentAccountCommand Remove(Guid? account = null) => new()
    {
        SellerId = _seller.PublicId,
        AccountId = account ?? _account.PublicId,
        ActingIdentityId = _person
    };

    [UnitFact]
    public async Task GivenAnOwner_WhenTheyReplaceCredentialsTheCompanyAccepts_ThenTheNewOnesAreStoredAndShownByTheirLastFour()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Replacer().HandleAsync(Replace(), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([PaymentAccountMessages.CredentialsReplaced], result.Messages);
        var stored = JsonSerializer.Deserialize<Dictionary<string, string>>(
            new TestProtector().Unprotect(_account.Credentials))!;
        Assert.Equal("test_secret_9999", stored[TestGatewayFactory.ApiKeyField]);
        Assert.Equal("9999", _account.CredentialHints[TestGatewayFactory.ApiKeyField]);
        Assert.Contains("replaced", _seller.Changes.Last().After);
        Assert.Equal("9999", result.Data!.Credentials.Single(hint => hint.Name == "api_key").Shown);
        Assert.Equal(GatewayOperations.CheckCredentials, Assert.Single(_factory.Gateway("acct_2").Calls).Operation);
    }

    [UnitTheory]
    [InlineData(MemberRole.Admin)]
    [InlineData(MemberRole.Viewer)]
    public async Task GivenAnAdminOrViewer_WhenTheyReplaceOrRemoveAnAccount_ThenTheyAreRefused(MemberRole role)
    {
        // Given
        await MemberAsync(role);

        // When
        var replaced = await Replacer().HandleAsync(Replace(), Token);
        var removed = await Remover().HandleAsync(Remove(), Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], replaced.Errors);
        Assert.Equal([SellerAccessMessages.RoleForbids], removed.Errors);
        Assert.Equal((PaymentAccountState.Active, "v3:old"), (_account.State, _account.Credentials));
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenItsOwnerReplacesOrRemovesAnAccount_ThenTheyAreRefused()
    {
        // Given
        _seller.State = SellerState.Suspended;
        await MemberAsync();

        // When
        var replaced = await Replacer().HandleAsync(Replace(), Token);
        var removed = await Remover().HandleAsync(Remove(), Token);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], replaced.Errors);
        Assert.Equal([SellerAccessMessages.Suspended], removed.Errors);
    }

    [UnitFact]
    public async Task GivenAnUnknownARemovedAndAnotherSellersAccount_WhenTheOwnerReplacesOrRemovesThem_ThenTheyAreNotFound()
    {
        // Given
        await MemberAsync();
        var elsewhere = Connected(Seller.Create("Beta", "BR", _clock.GetUtcNow()));
        var removedAccount = Connected(_seller);
        removedAccount.State = PaymentAccountState.Removed;

        foreach (var id in new[] { Guid.NewGuid(), elsewhere.PublicId, removedAccount.PublicId })
        {
            // When
            var replaced = await Replacer().HandleAsync(Replace(id), Token);
            var removed = await Remover().HandleAsync(Remove(id), Token);

            // Then
            Assert.Equal([PaymentAccountMessages.AccountNotFound], replaced.Errors);
            Assert.Equal([PaymentAccountMessages.AccountNotFound], removed.Errors);
        }

        Assert.Equal(PaymentAccountState.Active, elsewhere.State);
    }

    [UnitFact]
    public async Task GivenAMissingAndAMalformedCredential_WhenTheOwnerReplaces_ThenEachIsRefusedAndTheOldOnesKept()
    {
        // Given
        await MemberAsync();

        // When
        var missing = await Replacer().HandleAsync(Replace(apiKey: " "), Token);
        var malformed = await Replacer().HandleAsync(Replace(apiKey: "bad key"), Token);

        // Then
        Assert.Equal([PaymentAccountMessages.CredentialRequired("Secret key")], missing.Errors);
        Assert.Single(malformed.Errors);
        Assert.False(malformed.Success);
        Assert.Equal("v3:old", _account.Credentials);
    }

    [UnitFact]
    public async Task GivenTheCompanyRejectsOrCannotBeReached_WhenTheOwnerReplaces_ThenTheOldCredentialsAreKept()
    {
        // Given
        await MemberAsync();
        _factory.Gateway("acct_2").Script(GatewayOperations.CheckCredentials,
            GatewayResult<bool>.Declined("authentication_required"));
        _factory.Gateway("acct_2").Script(GatewayOperations.CheckCredentials,
            GatewayResult<bool>.Unavailable("timeout", outcomeUnknown: false));

        // When
        var rejected = await Replacer().HandleAsync(Replace(), Token);
        var unreachable = await Replacer().HandleAsync(Replace(), Token);

        // Then
        Assert.Equal([PaymentAccountMessages.CredentialsRejected], rejected.Errors);
        Assert.Equal([PaymentAccountMessages.CompanyUnavailable], unreachable.Errors);
        Assert.Equal(("v3:old", "1111"), (_account.Credentials, _account.CredentialHints["api_key"]));
    }

    [UnitFact]
    public async Task GivenACompanyNoLongerRegistered_WhenTheOwnerReplacesItsCredentials_ThenItIsRefused()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Replacer(new TestGatewayFactory("another")).HandleAsync(Replace(), Token);

        // Then
        Assert.Equal([PaymentAccountMessages.CompanyUnknown], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnAccountRemovedMeanwhile_WhenTheOwnerReplacesOrRemovesIt_ThenItIsNotFound()
    {
        // Given
        await MemberAsync();
        _connections.Vanished = true;

        // When
        var replaced = await Replacer().HandleAsync(Replace(), Token);
        var removed = await Remover().HandleAsync(Remove(), Token);

        // Then
        Assert.Equal([PaymentAccountMessages.AccountNotFound], replaced.Errors);
        Assert.Equal([PaymentAccountMessages.AccountNotFound], removed.Errors);
    }

    [UnitFact]
    public async Task GivenAnOwner_WhenTheyRemoveAnAccount_ThenItIsRemovedAndRecorded()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Remover().HandleAsync(Remove(), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([PaymentAccountMessages.Removed], result.Messages);
        Assert.Equal(PaymentAccountState.Removed, _account.State);
        Assert.Equal(PaymentAccountState.Removed, result.Data!.State);
        Assert.Null(_seller.Changes.Last().After);
    }
}
