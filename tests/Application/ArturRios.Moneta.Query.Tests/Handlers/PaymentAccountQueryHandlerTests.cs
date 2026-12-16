using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class PaymentAccountQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<PaymentAccount, long> _accounts = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Catalog _catalog = new(new FakePaymentGatewayFactory("fake"), new FakePaymentGatewayFactory("other"));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private sealed class Catalog(params IPaymentGatewayFactory[] factories) : IPaymentGatewayCatalog
    {
        public IReadOnlyList<string> Companies => [.. factories.Select(factory => factory.Company)];

        public IPaymentGatewayFactory? Find(string company) =>
            factories.FirstOrDefault(factory => factory.Company == company);
    }

    private sealed class Addresses : IPaymentNotificationAddresses
    {
        public Uri For(PaymentAccount account) => new($"https://api.test/webhooks/{account.Company}/{account.PublicId}");
    }

    private ListPaymentAccountsQueryHandler Handler() =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _accounts, _catalog,
            new Addresses());

    private async Task<PaymentAccount> AccountAsync(Seller seller, string company, DateTimeOffset at,
        PaymentAccountState state = PaymentAccountState.Active)
    {
        var account = PaymentAccount.Connect(seller, company, "v1:secret", 1,
            new Dictionary<string, string> { [FakePaymentGatewayFactory.AccountField] = "acct_1" },
            [PaymentMethodKind.Card], ["BRL", "USD"], _person, at);
        account.State = state;
        await _accounts.CreateAsync(account, Token);

        return account;
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyListThePaymentAccounts_ThenTheyGetTheActiveOnesOldestFirstWithoutSecrets()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        var elsewhere = Seller.Create("Beta", "BR", s_now);
        await _members.CreateAsync(Member.Create(seller, _person, "Ada", "ada@example.com", MemberRole.Viewer, s_now),
            Token);
        var second = await AccountAsync(seller, "other", s_now.AddHours(1));
        var first = await AccountAsync(seller, "fake", s_now);
        await AccountAsync(seller, "fake", s_now.AddDays(-1), PaymentAccountState.Removed);
        await AccountAsync(elsewhere, "fake", s_now);

        // When
        var result = await Handler().HandleAsync(new ListPaymentAccountsQuery
        {
            SellerId = seller.PublicId,
            IdentityId = _person
        }, Token);

        // Then
        Assert.Equal([PaymentAccountMessages.Retrieved], result.Messages);
        Assert.Equal([first.PublicId, second.PublicId], result.Data!.Accounts.Select(account => account.Id));
        var shown = result.Data.Accounts[0];
        Assert.Equal(new Uri($"https://api.test/webhooks/fake/{first.PublicId}"), shown.NotificationAddress);
        Assert.Equal(("account", "Account", "acct_1"),
            Assert.Single(shown.Credentials) is var hint ? (hint.Name, hint.Label, hint.Shown) : default);
    }

    [UnitFact]
    public async Task GivenSomeoneNotAMember_WhenTheyListThePaymentAccounts_ThenTheSellerIsNotFound()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);

        // When
        var result = await Handler().HandleAsync(new ListPaymentAccountsQuery
        {
            SellerId = seller.PublicId,
            IdentityId = _person
        }, Token);

        // Then
        Assert.Equal([SellerAccessMessages.NotFound], result.Errors);
    }

    [UnitFact]
    public async Task GivenTheRegisteredCompanies_WhenTheyAreListed_ThenEachComesWithTheCredentialsItAsksFor()
    {
        // When
        var result = await new ListPaymentCompaniesQueryHandler(_catalog).HandleAsync(new ListPaymentCompaniesQuery(),
            Token);

        // Then
        Assert.Equal([PaymentAccountMessages.CompaniesRetrieved], result.Messages);
        Assert.Equal(["fake", "other"], result.Data!.Companies.Select(company => company.Company));
        var field = Assert.Single(result.Data.Companies[0].Fields);
        Assert.Equal(("account", "Account", false), (field.Name, field.Label, field.Secret));
    }
}
