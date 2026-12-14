using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Output;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class CheckoutPageCommandHandlerTests
{
    private const string Token = "tok_visa";

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 14, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Checkout, long> _checkouts = new();
    private readonly AsyncFakeRepository<PaymentOrderEntry, long> _orders = new();
    private readonly AsyncFakeRepository<Coupon, long> _coupons = new();
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly AsyncFakeRepository<PaymentMethod, long> _methods = new();
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly FakePaymentGateway _gateway = new("fake", ["BRL", "USD"]);
    private readonly Events _events = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly PaymentAccount _account;

    public CheckoutPageCommandHandlerTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        _account = PaymentAccount.Connect(_seller, "fake", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL", "USD"], _person, _clock.GetUtcNow());

        foreach (var (currency, position) in new[] { ("BRL", 1), ("USD", 1) })
        {
            _orders.CreateAsync(new PaymentOrderEntry
            {
                Method = PaymentMethodKind.Card,
                Currency = currency,
                PaymentAccount = _account,
                Position = position
            }).GetAwaiter().GetResult();
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private CheckoutPages Pages() => new(_checkouts, _orders, _clock);

    private CheckoutPayments Payments() => new(_checkouts, _customers, _methods, _subscriptions, _bills, _payments,
        new Gateways(_gateway), _events, new Links(), new Transactions(), _clock);

    private async Task<Checkout> OpenAsync(ProductKind kind = ProductKind.Plan, int? trial = null, long? usd = 300,
        Coupon? coupon = null, string? email = "ada@example.com", bool details = true, string country = "BR")
    {
        var product = Product.Create(_seller, "Pro", "The pro plan", kind, _person, _clock.GetUtcNow());
        var price = Price.Create(product, new PriceTerms(1000, usd, kind == ProductKind.Plan ? PriceInterval.Monthly : null,
            trial, false), _person, _clock.GetUtcNow());
        var checkout = Checkout.Open(Integration.Create(_seller, "App", _person, _clock.GetUtcNow()),
            new CheckoutTerms(price, 1, coupon, null, email, "user-42", new Dictionary<string, string> { ["k"] = "v" },
                "https://app.example.com/ok", "https://app.example.com/back", _clock.GetUtcNow().AddHours(2)),
            _clock.GetUtcNow());

        if (details)
        {
            checkout.SetCustomerDetails(email ?? "ada@example.com", "Ada", country, null);
        }

        await _checkouts.CreateAsync(checkout, Ct);

        return checkout;
    }

    private async Task<Coupon> CouponAsync(decimal percent = 10, CouponDuration duration = CouponDuration.Once)
    {
        var coupon = Coupon.Create(_seller, new CouponTerms("WELCOME", percent, null, null, duration, null, null, 5), [],
            _person, _clock.GetUtcNow());
        await _coupons.CreateAsync(coupon, Ct);

        return coupon;
    }

    private async Task<DataOutput<CheckoutPageCommandOutput?>> EnterAndPayAsync(Checkout checkout)
    {
        var entry = await new PrepareCardEntryCommandHandler(Pages(), Payments(), new Gateways(_gateway))
            .HandleAsync(new PrepareCardEntryCommand { CheckoutId = checkout.PublicId }, Ct);
        Assert.True(entry.Success, string.Join(", ", entry.Errors));

        return await Pay(checkout);
    }

    private Task<DataOutput<CheckoutPageCommandOutput?>> Pay(Checkout checkout, string? token = Token) =>
        new PayCheckoutCommandHandler(Pages(), Payments())
            .HandleAsync(new PayCheckoutCommand { CheckoutId = checkout.PublicId, EntryToken = token }, Ct);

    private Task<DataOutput<CheckoutPageCommandOutput?>> Refresh(Checkout checkout) =>
        new RefreshCheckoutCommandHandler(Pages(), Payments())
            .HandleAsync(new RefreshCheckoutCommand { CheckoutId = checkout.PublicId }, Ct);

    private CardConfirmationRequest LastConfirmation() =>
        (CardConfirmationRequest)_gateway.Calls.Last(call => call.Operation == GatewayOperations.ConfirmCard).Request!;

    // Steps 2 and 3.

    private Task<DataOutput<CheckoutPageCommandOutput?>> Details(Checkout checkout, string country = "BR",
        string? tax = null, string name = "Ada Lovelace", string email = "Ada@Example.com") =>
        new SetCheckoutCustomerCommandHandler(Pages(), _checkouts, new SetCheckoutCustomerCommandValidator())
            .HandleAsync(new SetCheckoutCustomerCommand
            {
                CheckoutId = checkout.PublicId,
                Email = email,
                Name = name,
                BillingCountry = country,
                TaxNumber = tax
            }, Ct);

    [UnitTheory]
    [InlineData("br", "BRL", 1000L)]
    [InlineData("US", "USD", 300L)]
    public async Task GivenACountry_WhenTheCustomerGivesTheirDetails_ThenTheCurrencyAndTotalFollowIt(string country,
        string currency, long total)
    {
        // Given
        var checkout = await OpenAsync(details: false);

        // When
        var output = await Details(checkout, country);

        // Then
        Assert.Equal([CheckoutPageMessages.DetailsSaved], output.Messages);
        var view = output.Data!.Checkout;
        Assert.Equal((currency, (long?)total, "Ada@Example.com", "Ada Lovelace", country.ToUpperInvariant()),
            (view.Currency, view.Total, view.Email, view.CustomerName, view.BillingCountry));
        Assert.Equal([PaymentMethodKind.Card], view.Methods);
    }

    [UnitFact]
    public async Task GivenAPriceWithoutUsd_WhenACustomerAbroadGivesTheirDetails_ThenTheyCannotBuyIt()
    {
        // Given
        var checkout = await OpenAsync(usd: null, details: false);

        // When
        var output = await Details(checkout, "US");

        // Then
        Assert.Equal([CheckoutPageMessages.NoAmountInCurrency], output.Errors);
        Assert.Null(checkout.Currency);
    }

    [UnitTheory]
    [InlineData("BR", null, CheckoutPageMessages.TaxNumberRequired)]
    [InlineData("BR", "123.456.789-00", CheckoutPageMessages.TaxNumberInvalid)]
    [InlineData("BR", "529.982.247-25", null)]
    [InlineData("US", null, null)]
    public async Task GivenASellerThatIssuesInvoices_WhenABrazilianCustomerGivesTheirDetails_ThenACpfOrCnpjIsRequired(
        string country, string? tax, string? error)
    {
        // Given
        _seller.InvoicesOn = true;
        var checkout = await OpenAsync(details: false);

        // When
        var output = await Details(checkout, country, tax);

        // Then
        Assert.Equal(error is null ? [] : [error], output.Errors);
    }

    [UnitTheory]
    [InlineData("", "BR", "a@b.co", CheckoutPageMessages.NameInvalid)]
    [InlineData("Ada", "XX", "a@b.co", CheckoutPageMessages.CountryInvalid)]
    [InlineData("Ada", "BR", "nope", CheckoutMessages.EmailInvalid)]
    public async Task GivenAnInvalidField_WhenTheCustomerGivesTheirDetails_ThenItIsNamed(string name, string country,
        string email, string error)
    {
        // Given
        var checkout = await OpenAsync(details: false);

        // When
        var output = await Details(checkout, country, name: name, email: email);

        // Then
        Assert.Equal([error], output.Errors);
    }

    [UnitFact]
    public async Task GivenNoCheckout_WhenItsPageActs_ThenItDoesNotExist()
    {
        // When
        var output = await new SetCheckoutCustomerCommandHandler(Pages(), _checkouts,
            new SetCheckoutCustomerCommandValidator()).HandleAsync(new SetCheckoutCustomerCommand
            {
                CheckoutId = Guid.NewGuid(),
                Email = "a@b.co",
                Name = "A",
                BillingCountry = "BR"
            }, Ct);

        // Then
        Assert.Equal([CheckoutPageMessages.NotFound], output.Errors);
    }

    // Step 4.

    [UnitFact]
    public async Task GivenASellerThatForbidsTypedCoupons_WhenTheCustomerTypesOne_ThenItIsRefused()
    {
        // Given
        var checkout = await OpenAsync();
        await CouponAsync();

        // When
        var output = await new ApplyCheckoutCouponCommandHandler(Pages(), _checkouts, _coupons)
            .HandleAsync(new ApplyCheckoutCouponCommand { CheckoutId = checkout.PublicId, Code = "welcome" }, Ct);

        // Then
        Assert.Equal([CheckoutPageMessages.CouponCodesNotAllowed], output.Errors);
        Assert.Null(checkout.Coupon);
    }

    [UnitFact]
    public async Task GivenASellerThatAllowsTypedCoupons_WhenTheCustomerTypesOneAndRemovesIt_ThenTheTotalFollows()
    {
        // Given
        _seller.CustomerCouponCodes = true;
        var checkout = await OpenAsync();
        await CouponAsync();

        // When
        var applied = await new ApplyCheckoutCouponCommandHandler(Pages(), _checkouts, _coupons)
            .HandleAsync(new ApplyCheckoutCouponCommand { CheckoutId = checkout.PublicId, Code = "welcome" }, Ct);
        var unknown = await new ApplyCheckoutCouponCommandHandler(Pages(), _checkouts, _coupons)
            .HandleAsync(new ApplyCheckoutCouponCommand { CheckoutId = checkout.PublicId, Code = "nope" }, Ct);
        var removed = await new RemoveCheckoutCouponCommandHandler(Pages(), _checkouts)
            .HandleAsync(new RemoveCheckoutCouponCommand { CheckoutId = checkout.PublicId }, Ct);

        // Then
        Assert.Equal(("WELCOME", 100L, 900L), (applied.Data!.Checkout.CouponCode, applied.Data.Checkout.Discount!.Value,
            applied.Data.Checkout.Total!.Value));
        Assert.Equal([CheckoutMessages.CouponUnknown], unknown.Errors);
        Assert.Equal((null, 1000L), (removed.Data!.Checkout.CouponCode, removed.Data.Checkout.Total!.Value));
    }

    // Step 5.

    [UnitTheory]
    [InlineData(ProductKind.Plan, null, "PayAndSave")]
    [InlineData(ProductKind.Plan, 14, "Save")]
    [InlineData(ProductKind.OneOff, null, "Pay")]
    public async Task GivenAProduct_WhenTheCardFieldsAreRequested_ThenTheFirstCardAccountPreparesThemForItsMode(
        ProductKind kind, int? trial, string mode)
    {
        // Given
        var checkout = await OpenAsync(kind, trial);

        // When
        var output = await new PrepareCardEntryCommandHandler(Pages(), Payments(), new Gateways(_gateway))
            .HandleAsync(new PrepareCardEntryCommand { CheckoutId = checkout.PublicId }, Ct);

        // Then
        Assert.Equal([CheckoutPageMessages.CardEntryReady], output.Messages);
        var entry = output.Data!.CardEntry!;
        Assert.Equal(("fake", mode, mode == "Save" ? 0L : 1000L, "BRL"), (entry.Company, entry.Mode, entry.Amount, entry.Currency));
        Assert.Same(_account, checkout.PaymentAccount);
    }

    [UnitFact]
    public async Task GivenNoDetailsYet_WhenTheCardFieldsAreRequested_ThenTheDetailsComeFirst()
    {
        // Given
        var checkout = await OpenAsync(details: false);

        // When
        var output = await new PrepareCardEntryCommandHandler(Pages(), Payments(), new Gateways(_gateway))
            .HandleAsync(new PrepareCardEntryCommand { CheckoutId = checkout.PublicId }, Ct);

        // Then
        Assert.Equal([CheckoutPageMessages.DetailsMissing], output.Errors);
    }

    [UnitFact]
    public async Task GivenNoCardAccountForTheCurrency_WhenTheCardFieldsAreRequested_ThenCardIsNotOffered()
    {
        // Given
        var checkout = await OpenAsync(country: "US");
        await _orders.DeleteAsync(_orders.Query().Single(x => x.Currency == "USD"), Ct);

        // When
        var output = await new PrepareCardEntryCommandHandler(Pages(), Payments(), new Gateways(_gateway))
            .HandleAsync(new PrepareCardEntryCommand { CheckoutId = checkout.PublicId }, Ct);

        // Then
        Assert.Equal([CheckoutPageMessages.CardNotOffered], output.Errors);
        Assert.Empty(output.Data?.Checkout.Methods ?? []);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenTheCustomerTriesToPay_ThenTheSellerCannotTakePayments()
    {
        // Given
        var checkout = await OpenAsync();
        _seller.State = SellerState.Suspended;

        // When
        var entry = await new PrepareCardEntryCommandHandler(Pages(), Payments(), new Gateways(_gateway))
            .HandleAsync(new PrepareCardEntryCommand { CheckoutId = checkout.PublicId }, Ct);
        var paid = await Pay(checkout);

        // Then
        Assert.Equal([CheckoutPageMessages.SellerCannotTakePayments], entry.Errors);
        Assert.Equal([CheckoutPageMessages.SellerCannotTakePayments], paid.Errors);
    }

    [UnitFact]
    public async Task GivenAnExpiredCheckout_WhenTheCustomerTriesToPay_ThenItCanNoLongerBePaid()
    {
        // Given
        var checkout = await OpenAsync();
        _clock.Advance(TimeSpan.FromHours(3));

        // When
        var output = await new PrepareCardEntryCommandHandler(Pages(), Payments(), new Gateways(_gateway))
            .HandleAsync(new PrepareCardEntryCommand { CheckoutId = checkout.PublicId }, Ct);

        // Then
        Assert.Equal([CheckoutPageMessages.NotPayable], output.Errors);
    }

    // Steps 6 to 13.

    [UnitFact]
    public async Task GivenAPlanWithACoupon_WhenTheCustomerPays_ThenTheSubscriptionIsActiveWithTheCardAndEverythingIsRecorded()
    {
        // Given
        var coupon = await CouponAsync();
        var checkout = await OpenAsync(coupon: coupon);

        // When
        var output = await EnterAndPayAsync(checkout);

        // Then
        Assert.Equal([CheckoutPageMessages.Paid], output.Messages);
        Assert.Equal(CheckoutState.Paid, output.Data!.Checkout.State);
        var confirmation = LastConfirmation();
        var payment = Assert.Single(_payments.Query());
        Assert.Equal((CardEntryModes.PayAndSave, 900L, "BRL", payment.PublicId.ToString()),
            (confirmation.Mode, confirmation.Amount.Amount, confirmation.Amount.CurrencyCode, confirmation.Reference));
        var customer = Assert.Single(_customers.Query());
        Assert.Equal(("ada@example.com", "Ada", "BR", "user-42"),
            (customer.Email, customer.Name, customer.BillingCountry, customer.Reference));
        var subscription = Assert.Single(_subscriptions.Query());
        Assert.Equal((SubscriptionState.Active, "BRL", (int?)0), (subscription.State, subscription.Currency,
            subscription.CouponPeriodsLeft));
        var card = Assert.Single(_methods.Query());
        Assert.Same(card, subscription.DefaultMethod);
        Assert.Same(_account, card.PaymentAccount);
        var bill = Assert.Single(_bills.Query());
        Assert.Equal((BillState.Paid, 900L), (bill.State, bill.Total));
        Assert.Same(subscription, bill.Subscription);
        Assert.Equal((PaymentState.Succeeded, confirmation.IdempotencyKey), (payment.State, payment.IdempotencyKey.ToString()));
        Assert.Equal(1, coupon.Uses);
        Assert.Same(subscription, checkout.Subscription);
        Assert.Equal([EventTypes.CheckoutPaid, EventTypes.SubscriptionCreated], _events.Types);
        var paidEvent = (AppCheckoutView)_events.Recorded[0].Data;
        Assert.Equal((subscription.PublicId, bill.PublicId, (long?)900), (paidEvent.SubscriptionId!.Value,
            paidEvent.BillId!.Value, paidEvent.Total));
    }

    [UnitFact]
    public async Task GivenAPriceWithATrial_WhenANewCustomerPays_ThenTheCardIsSavedWithoutChargeAndTheTrialStarts()
    {
        // Given
        var checkout = await OpenAsync(trial: 14);

        // When
        var output = await EnterAndPayAsync(checkout);

        // Then
        Assert.True(output.Success);
        Assert.Equal(CardEntryModes.Save, LastConfirmation().Mode);
        var subscription = Assert.Single(_subscriptions.Query());
        Assert.Equal((SubscriptionState.Trialing, _clock.GetUtcNow().AddDays(14)),
            (subscription.State, subscription.TrialEnd!.Value));
        Assert.Empty(_bills.Query());
        Assert.Empty(_payments.Query());
        Assert.True(Assert.Single(_customers.Query()).HadTrialOf(checkout.Price.Product.Id));
    }

    [UnitFact]
    public async Task GivenACustomerWhoHadTheTrial_WhenTheyPayAgainForThatProduct_ThenTheyAreChargedAtOnce()
    {
        // Given: the same email in another case (FR-CU-01)
        var checkout = await OpenAsync(trial: 14, email: "ADA@example.com");
        var customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, _clock.GetUtcNow());
        customer.RecordTrial(checkout.Price.Product.Id);
        await _customers.CreateAsync(customer, Ct);

        // When
        await EnterAndPayAsync(checkout);

        // Then (AF-10)
        Assert.Equal(CardEntryModes.PayAndSave, LastConfirmation().Mode);
        Assert.Single(_customers.Query());
        Assert.Equal(SubscriptionState.Active, Assert.Single(_subscriptions.Query()).State);
        Assert.Same(customer, checkout.Customer);
    }

    [UnitFact]
    public async Task GivenAOneOffProduct_WhenTheCustomerPays_ThenItsBillIsPaidAndNoCardIsSaved()
    {
        // Given
        var checkout = await OpenAsync(ProductKind.OneOff);

        // When
        await EnterAndPayAsync(checkout);

        // Then
        Assert.Equal(CardEntryModes.Pay, LastConfirmation().Mode);
        Assert.Equal((BillReason.OneOff, BillState.Paid), (Assert.Single(_bills.Query()).Reason,
            _bills.Query().Single().State));
        Assert.Empty(_subscriptions.Query());
        Assert.Empty(_methods.Query());
        Assert.Equal([EventTypes.CheckoutPaid, EventTypes.BillPaid], _events.Types);
    }

    [UnitFact]
    public async Task GivenAFreeOneOffProduct_WhenTheCustomerPays_ThenItIsPaidWithoutCallingTheCompany()
    {
        // Given
        var checkout = await OpenAsync(ProductKind.OneOff, coupon: await CouponAsync(100));

        // When
        var output = await Pay(checkout, null);

        // Then
        Assert.Equal([CheckoutPageMessages.Paid], output.Messages);
        Assert.Equal((0L, BillState.Paid), (_bills.Query().Single().Total, _bills.Query().Single().State));
        Assert.Empty(_gateway.Calls);
    }

    [UnitTheory]
    [InlineData("card_declined", CheckoutPageMessages.Declined)]
    [InlineData(GatewayErrorCodes.CardCurrencyMismatch, CheckoutPageMessages.CardCurrencyMismatch)]
    public async Task GivenADecline_WhenTheCustomerPays_ThenTheCheckoutFailsAndMayBeTriedAgain(string code,
        string error)
    {
        // Given
        var checkout = await OpenAsync();
        _gateway.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.Declined(code));

        // When
        var failed = await EnterAndPayAsync(checkout);
        var retried = await EnterAndPayAsync(checkout);

        // Then (AF-08, AF-15)
        Assert.Equal([error], failed.Errors);
        Assert.Equal((CheckoutState.Failed, code), (failed.Data!.Checkout.State, failed.Data.Checkout.FailureCode));
        Assert.Equal([PaymentState.Failed, PaymentState.Succeeded], _payments.Query().OrderBy(x => x.Id)
            .Select(x => x.State));
        Assert.Equal(PaymentFailureKind.Decline, _payments.Query().OrderBy(x => x.Id).First().FailureKind);
        Assert.True(retried.Success);
        Assert.Equal([EventTypes.CheckoutFailed, EventTypes.CheckoutPaid, EventTypes.SubscriptionCreated],
            _events.Types);
    }

    [UnitFact]
    public async Task GivenABrazilianCardOnAUsdCheckout_WhenTheCustomerPays_ThenTheyAreToldToPayInBrl()
    {
        // Given
        var checkout = await OpenAsync(country: "US");
        _gateway.SetIssuerCountry(Token, "BR");

        // When
        var output = await EnterAndPayAsync(checkout);

        // Then (AF-15)
        Assert.Equal([CheckoutPageMessages.CardCurrencyMismatch], output.Errors);
        Assert.Equal(GatewayErrorCodes.CardCurrencyMismatch, checkout.FailureCode);
    }

    [UnitTheory]
    [InlineData(true, CheckoutState.Paid)]
    [InlineData(false, CheckoutState.Failed)]
    public async Task GivenThe3DSecureStep_WhenTheCustomerReturns_ThenTheConfirmationIsReadBack(bool succeeded,
        CheckoutState state)
    {
        // Given
        var checkout = await OpenAsync();
        _gateway.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("pi_secret"));

        // When
        var waiting = await EnterAndPayAsync(checkout);
        var stillWaiting = await Refresh(checkout);
        _gateway.CompleteCustomerStep(checkout.ConfirmationId!, succeeded);
        var returned = await Refresh(checkout);

        // Then (step 8)
        Assert.Equal([CheckoutPageMessages.NeedsCustomer], waiting.Messages);
        Assert.Equal(("pi_secret", CheckoutState.Processing), (waiting.Data!.CustomerAction,
            waiting.Data.Checkout.State));
        Assert.NotNull(stillWaiting.Data!.CustomerAction);
        Assert.Equal(CheckoutState.Processing, stillWaiting.Data.Checkout.State);
        Assert.Equal(state, returned.Data!.Checkout.State);
        Assert.Equal(succeeded ? PaymentState.Succeeded : PaymentState.Failed, _payments.Query().Single().State);
    }

    [UnitFact]
    public async Task GivenACompanyThatDidNotAct_WhenTheCustomerPays_ThenCardIsUnavailableAndTheCheckoutCanBeRetried()
    {
        // Given
        var checkout = await OpenAsync();
        _gateway.Script(GatewayOperations.ConfirmCard,
            GatewayResult<CardConfirmation>.Unavailable("down", outcomeUnknown: false));

        // When
        var output = await EnterAndPayAsync(checkout);

        // Then
        Assert.Equal([CheckoutPageMessages.CardUnavailable], output.Errors);
        Assert.True(checkout.CanPay(_clock.GetUtcNow()));
        Assert.Equal(PaymentFailureKind.CompanyFailure, _payments.Query().Single().FailureKind);
        Assert.Empty(_events.Types);
    }

    [UnitFact]
    public async Task GivenACompanyWhoseOutcomeIsUnknown_WhenTheCustomerPays_ThenTheCheckoutWaitsToBeSettled()
    {
        // Given
        var checkout = await OpenAsync();
        _gateway.ScriptActedButUnknown(GatewayOperations.ConfirmCard);

        // When
        var output = await EnterAndPayAsync(checkout);

        // Then (AF-16)
        Assert.Equal([CheckoutPageMessages.Processing], output.Messages);
        Assert.Equal(CheckoutState.Processing, checkout.State);
        Assert.Equal(PaymentState.Pending, _payments.Query().Single().State);
        Assert.False(checkout.CanPay(_clock.GetUtcNow()));
    }

    [UnitTheory]
    [InlineData(true, null, CheckoutPageMessages.CardEntryMissing)]
    [InlineData(false, "", CheckoutPageMessages.EntryTokenRequired)]
    public async Task GivenNoCardFieldsOrNoCard_WhenTheCustomerPays_ThenNothingIsCharged(bool skipEntry, string? token,
        string error)
    {
        // Given
        var checkout = await OpenAsync();

        if (!skipEntry)
        {
            await new PrepareCardEntryCommandHandler(Pages(), Payments(), new Gateways(_gateway))
                .HandleAsync(new PrepareCardEntryCommand { CheckoutId = checkout.PublicId }, Ct);
        }

        // When
        var output = await Pay(checkout, token ?? Token);

        // Then
        Assert.Equal([error], output.Errors);
        Assert.DoesNotContain(_gateway.Calls, call => call.Operation == GatewayOperations.ConfirmCard);
    }

    [UnitFact]
    public async Task GivenAPaidCheckout_WhenTheCustomerPaysAgain_ThenItCanNoLongerBePaid()
    {
        // Given
        var checkout = await OpenAsync();
        await EnterAndPayAsync(checkout);

        // When
        var output = await Pay(checkout);

        // Then (AF-02)
        Assert.Equal([CheckoutPageMessages.NotPayable], output.Errors);
        Assert.Single(_payments.Query());
    }

    private sealed class Transactions : ITransactions
    {
        public Task<bool> RunAsync(Func<Task<bool>> work, CancellationToken cancellationToken) => work();
    }

    private sealed class Gateways(FakePaymentGateway gateway) : IPaymentGateways
    {
        public ICardGateway? CardGateway(PaymentAccount account) => gateway;
    }

    private sealed class Events : IEventRecorder
    {
        public List<(string Type, object Data)> Recorded { get; } = [];

        public IReadOnlyList<string> Types => [.. Recorded.Select(x => x.Type)];

        public Task<Event> RecordAsync(Seller seller, string type, object data, CancellationToken cancellationToken)
        {
            Recorded.Add((type, data));

            return Task.FromResult(Event.Record(seller, type, data, DateTimeOffset.UnixEpoch));
        }
    }

    private sealed class Links : IUiLinks
    {
        public Uri Invitation(string token) => throw new NotSupportedException();

        public Uri Checkout(Guid checkoutId) => new($"https://ui.example.com/checkout/{checkoutId}");
    }
}
