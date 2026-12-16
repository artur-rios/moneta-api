using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Query.Tests.Handlers;

/// <summary>
///     UC-40: members search and view the seller's customers and export one's data; apps find and read customers
///     (FR-CU-03 to FR-CU-05, FR-AU-07).
/// </summary>
public class CustomerQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2027, 3, 10, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(s_now);
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<Receipt, long> _receipts = new();
    private readonly AsyncFakeRepository<PaymentMethod, long> _methods = new();
    private readonly Guid _owner = Guid.NewGuid();
    private readonly Guid _viewer = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Alpha", "BR", s_now.AddYears(-1));
    private readonly Seller _other = Seller.Create("Beta", "BR", s_now.AddYears(-1));
    private readonly Integration _integration;

    public CustomerQueryHandlerTests()
    {
        _integration = Integration.Create(_seller, "App", _owner, s_now);
        _integrations.CreateAsync(_integration).GetAwaiter().GetResult();
        _members.CreateAsync(Member.Create(_seller, _owner, "Owner", "owner@example.com", MemberRole.Owner, s_now))
            .GetAwaiter().GetResult();
        _members.CreateAsync(Member.Create(_seller, _viewer, "Viewer", "viewer@example.com", MemberRole.Viewer,
            s_now)).GetAwaiter().GetResult();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SellerAccess Access => new(_members, new AsyncFakeRepository<FormerMember, long>());

    private async Task<Customer> CustomerAsync(string email, string name, string? reference = null,
        Seller? seller = null)
    {
        var customer = Customer.Create(seller ?? _seller, email, name, "BR", reference, s_now.AddDays(-30));
        await _customers.CreateAsync(customer, Token);

        return customer;
    }

    /// <summary>A paid subscription of <paramref name="customer" />, its bill, its payment and its receipt.</summary>
    private async Task<(Subscription Subscription, Bill Bill, Payment Payment)> SubscribeAsync(Customer customer)
    {
        var at = s_now.AddDays(-5);
        var product = Product.Create(customer.Seller, "Pro", null, ProductKind.Plan, _owner, at);
        var price = Price.Create(product, new PriceTerms(1000, null, PriceInterval.Monthly, null, false), _owner,
            at);
        var checkout = Checkout.Open(Integration.Create(customer.Seller, "App", _owner, at), new CheckoutTerms(price,
            1, null, null, customer.Email, null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", at.AddHours(2)), at);
        checkout.SetCustomerDetails(customer.Email!, customer.Name!, customer.BillingCountry, null);
        var account = PaymentAccount.Connect(customer.Seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _owner, at);
        var card = PaymentMethod.Card(customer, account, "pm_1", "cus_1", "visa", "4242", 12, 2030, "BR", at);
        await _methods.CreateAsync(card, Token);
        var bill = Bill.ForCheckout(checkout, customer, at);
        var payment = Payment.Charge(bill, card, 1, at);
        payment.Succeed("ch_1", at, card);
        bill.MarkPaid(at);
        var subscription = Subscription.Start(checkout, customer, card, trial: false, at);
        bill.BelongTo(subscription);
        await _receipts.CreateAsync(Receipt.Issue(bill, payment, at), Token);
        await _subscriptions.CreateAsync(subscription, Token);
        await _bills.CreateAsync(bill, Token);
        await _payments.CreateAsync(payment, Token);

        return (subscription, bill, payment);
    }

    [UnitTheory]
    [InlineData("LOVELACE")]
    [InlineData("ada@EXAMPLE")]
    [InlineData("user-4")]
    public async Task GivenCustomers_WhenAMemberSearches_ThenTheSellersMatchesByEmailNameOrReferenceAreListed(
        string search)
    {
        // Main flow (seller area), steps 1 and 2
        var ada = await CustomerAsync("ada@example.com", "Ada Lovelace", "user-42");
        await CustomerAsync("bob@example.com", "Bob", "user-7x");
        await CustomerAsync("ada@example.com", "Ada Lovelace", "user-42", _other);

        var output = await new SearchSellerCustomersQueryHandler(Access, _customers).HandleAsync(
            new SearchSellerCustomersQuery { SellerId = _seller.PublicId, IdentityId = _viewer, Search = search },
            Token);

        Assert.Equal([SellerCustomerMessages.Found], output.Messages);
        var found = Assert.Single(output.Data!.Customers);
        Assert.Equal((ada.PublicId, "ada@example.com", "Ada Lovelace", "user-42"),
            (found.Id, found.Email, found.Name, found.Reference));
    }

    [UnitFact]
    public async Task GivenNoSearch_WhenAMemberListsCustomers_ThenTheSellersAreListedNewestFirst()
    {
        var first = await CustomerAsync("ada@example.com", "Ada");
        var second = Customer.Create(_seller, "bob@example.com", "Bob", "BR", null, s_now);
        await _customers.CreateAsync(second, Token);

        var output = await new SearchSellerCustomersQueryHandler(Access, _customers).HandleAsync(
            new SearchSellerCustomersQuery { SellerId = _seller.PublicId, IdentityId = _viewer }, Token);

        Assert.Equal([second.PublicId, first.PublicId], output.Data!.Customers.Select(x => x.Id));
    }

    [UnitFact]
    public async Task GivenACustomer_WhenAMemberOpensThem_ThenTheirDetailsSubscriptionsBillsAndPaymentsAreShown()
    {
        // Step 3
        var ada = await CustomerAsync("ada@example.com", "Ada Lovelace", "user-42");
        var (subscription, bill, payment) = await SubscribeAsync(ada);

        var output = await new GetSellerCustomerQueryHandler(Access, _customers, _subscriptions, _bills, _payments)
            .HandleAsync(new GetSellerCustomerQuery
            {
                SellerId = _seller.PublicId,
                IdentityId = _viewer,
                CustomerId = ada.PublicId
            }, Token);

        Assert.Equal([SellerCustomerMessages.Retrieved], output.Messages);
        var view = output.Data!.Customer;
        Assert.Equal((ada.PublicId, "user-42", s_now.AddDays(-30)), (view.Id, view.Reference, view.CreatedAt));
        Assert.Equal(subscription.PublicId, Assert.Single(view.Subscriptions).Id);
        var shown = Assert.Single(view.Bills);
        Assert.Equal((bill.PublicId, payment.PublicId), (shown.Id, Assert.Single(shown.Payments).Id));
    }

    [UnitFact]
    public async Task GivenAnotherSellersCustomer_WhenAMemberOpensThem_ThenTheyAreNotFound()
    {
        // AF-03 (FR-AU-07)
        var bob = await CustomerAsync("bob@example.com", "Bob", seller: _other);

        var output = await new GetSellerCustomerQueryHandler(Access, _customers, _subscriptions, _bills, _payments)
            .HandleAsync(new GetSellerCustomerQuery
            {
                SellerId = _seller.PublicId,
                IdentityId = _owner,
                CustomerId = bob.PublicId
            }, Token);

        Assert.Equal([SellerCustomerMessages.NotFound], output.Errors);
        Assert.Equal(404, SellerCustomerMessages.StatusCodes[SellerCustomerMessages.NotFound]);
    }

    private ExportSellerCustomerQueryHandler Exporter() =>
        new(Access, _customers, _subscriptions, _bills, _payments, _receipts, _methods, _clock);

    [UnitFact]
    public async Task GivenACustomer_WhenAnOwnerExportsTheirData_ThenOneDocumentHoldsEverythingKeptAboutThem()
    {
        // Step 4 (FR-CU-05)
        var ada = await CustomerAsync("ada@example.com", "Ada Lovelace", "user-42");
        var (subscription, bill, payment) = await SubscribeAsync(ada);

        var output = await Exporter().HandleAsync(new ExportSellerCustomerQuery
        {
            SellerId = _seller.PublicId,
            IdentityId = _owner,
            CustomerId = ada.PublicId
        }, Token);

        Assert.Equal([SellerCustomerMessages.Exported], output.Messages);
        var export = output.Data!.Export;
        Assert.Equal((s_now, "Alpha", ada.PublicId, "ada@example.com"),
            (export.ExportedAt, export.Seller, export.Customer.Id, export.Customer.Email));
        Assert.Equal(subscription.PublicId, Assert.Single(export.Subscriptions).Id);
        Assert.Equal(bill.PublicId, Assert.Single(export.Bills).Id);
        Assert.Equal(payment.PublicId, Assert.Single(export.Payments).Id);
        Assert.Equal(1L, Assert.Single(export.Receipts).Number);
        Assert.Equal(("visa", "4242"), (Assert.Single(export.PaymentMethods).CardBrand,
            export.PaymentMethods[0].CardLast4));
        Assert.Equal(JsonValueKind.Object, JsonSerializer.SerializeToElement(export).ValueKind);
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyExportACustomer_ThenItIsForbidden()
    {
        // AF-04
        var ada = await CustomerAsync("ada@example.com", "Ada Lovelace");

        var output = await Exporter().HandleAsync(new ExportSellerCustomerQuery
        {
            SellerId = _seller.PublicId,
            IdentityId = _viewer,
            CustomerId = ada.PublicId
        }, Token);

        Assert.Equal([SellerAccessMessages.RoleForbids], output.Errors);
        Assert.Equal(403, SellerCustomerMessages.StatusCodes[SellerAccessMessages.RoleForbids]);
    }

    [UnitFact]
    public async Task GivenAnotherSellersCustomer_WhenAnOwnerExportsThem_ThenTheyAreNotFound()
    {
        var bob = await CustomerAsync("bob@example.com", "Bob", seller: _other);

        var output = await Exporter().HandleAsync(new ExportSellerCustomerQuery
        {
            SellerId = _seller.PublicId,
            IdentityId = _owner,
            CustomerId = bob.PublicId
        }, Token);

        Assert.Equal([SellerCustomerMessages.NotFound], output.Errors);
    }

    [UnitTheory]
    [InlineData("ADA@example.com", null)]
    [InlineData(null, "user-42")]
    public async Task GivenACustomer_WhenTheAppFindsThemByEmailOrReference_ThenOnlyTheSellersMatchIsAnswered(
        string? email, string? reference)
    {
        // Main flow (App API), step 3
        var ada = await CustomerAsync("ada@example.com", "Ada Lovelace", "user-42");
        await CustomerAsync("ada@example.com", "Ada Lovelace", "user-42", _other);

        var output = await new FindAppCustomersQueryHandler(new AppAccess(_integrations), _customers).HandleAsync(
            new FindAppCustomersQuery { IntegrationId = _integration.PublicId, Email = email, Reference = reference },
            Token);

        Assert.Equal([AppCustomerMessages.Found], output.Messages);
        var found = Assert.Single(output.Data!.Customers);
        Assert.Equal((ada.PublicId, "ada@example.com", "Ada Lovelace", "BR", "user-42"),
            (found.Id, found.Email, found.Name, found.BillingCountry, found.Reference));
    }

    [UnitFact]
    public async Task GivenNeitherEmailNorReference_WhenTheAppFindsCustomers_ThenItIsRefusedWith400()
    {
        var output = await new FindAppCustomersQueryHandler(new AppAccess(_integrations), _customers).HandleAsync(
            new FindAppCustomersQuery { IntegrationId = _integration.PublicId }, Token);

        Assert.Equal([AppCustomerMessages.LookupRequired], output.Errors);
        Assert.Equal(400, AppCustomerMessages.StatusCodes[AppCustomerMessages.LookupRequired]);
    }

    [UnitFact]
    public async Task GivenACustomer_WhenTheAppReadsThem_ThenTheirSubscriptionsBillsAndPaymentsComeWithThem()
    {
        var ada = await CustomerAsync("ada@example.com", "Ada Lovelace", "user-42");
        var (subscription, bill, payment) = await SubscribeAsync(ada);

        var output = await new GetAppCustomerQueryHandler(new AppAccess(_integrations), _customers, _subscriptions,
                _bills, _payments)
            .HandleAsync(new GetAppCustomerQuery { IntegrationId = _integration.PublicId, CustomerId = ada.PublicId },
                Token);

        Assert.Equal([AppCustomerMessages.Retrieved], output.Messages);
        var view = output.Data!.Customer;
        Assert.Equal((ada.PublicId, subscription.PublicId, bill.PublicId, payment.PublicId), (view.Id,
            Assert.Single(view.Subscriptions).Id, Assert.Single(view.Bills).Id, Assert.Single(view.Payments).Id));
    }

    [UnitFact]
    public async Task GivenAnotherSellersCustomer_WhenTheAppReadsThem_ThenTheyAreNotFound()
    {
        // AF-03
        var bob = await CustomerAsync("bob@example.com", "Bob", seller: _other);

        var output = await new GetAppCustomerQueryHandler(new AppAccess(_integrations), _customers, _subscriptions,
                _bills, _payments)
            .HandleAsync(new GetAppCustomerQuery { IntegrationId = _integration.PublicId, CustomerId = bob.PublicId },
                Token);

        Assert.Equal([AppCustomerMessages.NotFound], output.Errors);
        Assert.Equal(404, AppCustomerMessages.StatusCodes[AppCustomerMessages.NotFound]);
    }

    [UnitFact]
    public async Task GivenTheSellersSubscription_WhenTheAppReadsIt_ThenItGetsItWithWhetherItGivesAccess()
    {
        // The App API's subscription read (§5.9, FR-EV-13)
        var ada = await CustomerAsync("ada@example.com", "Ada Lovelace");
        var (subscription, _, _) = await SubscribeAsync(ada);

        var output = await new GetAppSubscriptionQueryHandler(new AppAccess(_integrations), _subscriptions)
            .HandleAsync(new GetAppSubscriptionQuery
            {
                IntegrationId = _integration.PublicId,
                SubscriptionId = subscription.PublicId
            }, Token);

        Assert.Equal([AppSubscriptionMessages.Retrieved], output.Messages);
        var view = output.Data!.Subscription;
        Assert.Equal((subscription.PublicId, ada.PublicId, subscription.State, true),
            (view.Id, view.CustomerId, view.State, view.GivesAccess));
        Assert.Equal(200, AppSubscriptionMessages.StatusCodes[AppSubscriptionMessages.Retrieved]);
    }

    [UnitFact]
    public async Task GivenAnotherSellersOrNoSubscription_WhenTheAppReadsIt_ThenItIsNotFound()
    {
        // FR-AU-07: another seller's subscription is answered as if it did not exist
        var bob = await CustomerAsync("bob@example.com", "Bob", seller: _other);
        var (theirs, _, _) = await SubscribeAsync(bob);
        var handler = new GetAppSubscriptionQueryHandler(new AppAccess(_integrations), _subscriptions);

        var other = await handler.HandleAsync(new GetAppSubscriptionQuery
        {
            IntegrationId = _integration.PublicId,
            SubscriptionId = theirs.PublicId
        }, Token);
        var none = await handler.HandleAsync(new GetAppSubscriptionQuery
        {
            IntegrationId = _integration.PublicId,
            SubscriptionId = Guid.NewGuid()
        }, Token);

        Assert.Equal([AppSubscriptionMessages.NotFound], other.Errors);
        Assert.Equal([AppSubscriptionMessages.NotFound], none.Errors);
        Assert.Equal(404, AppSubscriptionMessages.StatusCodes[AppSubscriptionMessages.NotFound]);
    }
}
