using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>UC-30: the customer pays an overdue bill by card, on its page or with a saved card in their session.</summary>
public class BillPaymentTests
{
    private const string Token = "tok_visa";
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(s_start.AddDays(35));
    private readonly AsyncFakeRepository<Subscription, long> _subscriptions = new();
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<PaymentMethod, long> _methods = new();
    private readonly AsyncFakeRepository<PaymentOrderEntry, long> _orders = new();
    private readonly AccountGateways _gateways = new();
    private readonly RecordingEvents _events = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly PaymentAccount _first;
    private readonly PaymentAccount _second;
    private readonly Customer _customer;
    private readonly Price _price;

    public BillPaymentTests()
    {
        _seller = Seller.Create("Alpha", "BR", s_start.AddYears(-1));
        _first = Account(1, "first");
        _second = Account(2, "second");
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, _person, s_start);
        _price = Price.Create(product, new PriceTerms(5_000, null, PriceInterval.Monthly, null, false), _person,
            s_start);

        foreach (var (account, position) in new[] { (_first, 1), (_second, 2) })
        {
            _orders.CreateAsync(new PaymentOrderEntry
            {
                Method = PaymentMethodKind.Card,
                Currency = "BRL",
                PaymentAccount = account,
                Position = position
            }).GetAwaiter().GetResult();
        }
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakePaymentGateway First => _gateways.For(_first);

    private FakePaymentGateway Second => _gateways.For(_second);

    private PaymentAccount Account(long id, string company)
    {
        var account = PaymentAccount.Connect(_seller, company, "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, s_start);
        account.Id = id;

        return account;
    }

    private Renewals Renewals() => new(_subscriptions, _bills, _payments,
        new AsyncFakeRepository<OutgoingEmail, long>(), _gateways, _events, new RecordingOutbox(), new TestLinks(),
        new TestTransactions(), _clock, new SubscriptionChanges(_subscriptions, _bills, _payments,
            new AsyncFakeRepository<Price, long>(), new AsyncFakeRepository<Coupon, long>(), _gateways, _events,
            new TestTransactions(), _clock));

    private BillPayments Payments() => new(Renewals(), _bills, _payments, _methods, _orders, _gateways,
        new TestTransactions(), _clock);

    private PaymentMethod Card(Customer customer, PaymentAccount account, string token = "pm_1")
    {
        var method = PaymentMethod.Card(customer, account, token, "cus_1", "visa", "4242", 12, 2030, "BR", s_start);
        _methods.CreateAsync(method).GetAwaiter().GetResult();

        return method;
    }

    /// <summary>A subscription whose renewal failed: PastDue, its bill Open, retried by the scheduler.</summary>
    private async Task<Bill> OverdueAsync(Customer? customer = null)
    {
        var owner = customer ?? _customer;
        var checkout = Checkout.Open(Integration.Create(_seller, "App", _person, s_start), new CheckoutTerms(_price, 1,
            null, null, owner.Email!, null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails(owner.Email!, "Ada", "BR", null);
        var method = Card(owner, _first, "pm_default");
        var subscription = Subscription.Start(checkout, owner, method, false, s_start);
        subscription.UseMethods(method, null);
        await _subscriptions.CreateAsync(subscription, Ct);
        var bill = Bill.ForRenewal(subscription, new CheckoutTotals(5_000, 5_000, 0, 5_000), null,
            subscription.CurrentPeriodEnd, subscription.CurrentPeriodEnd.AddMonths(1));
        bill.BelongTo(subscription);
        subscription.FallPastDue(bill);
        bill.Failed(subscription.CurrentPeriodStart);
        await _bills.CreateAsync(bill, Ct);

        return bill;
    }

    private Task<DataOutput<BillPageCommandOutput?>> EntryAsync(Bill bill) =>
        new PrepareBillCardEntryCommandHandler(Payments())
            .HandleAsync(new PrepareBillCardEntryCommand { BillId = bill.PublicId }, Ct);

    private Task<DataOutput<BillPageCommandOutput?>> PayAsync(Bill bill, string? token = Token) =>
        new PayBillCommandHandler(Payments()).HandleAsync(new PayBillCommand { BillId = bill.PublicId, EntryToken = token },
            Ct);

    private async Task<DataOutput<BillPageCommandOutput?>> EnterAndPayAsync(Bill bill)
    {
        await EntryAsync(bill);

        return await PayAsync(bill);
    }

    private Task<DataOutput<BillPageCommandOutput?>> RefreshAsync(Bill bill) =>
        new RefreshBillCommandHandler(Payments()).HandleAsync(new RefreshBillCommand { BillId = bill.PublicId }, Ct);

    private Task<DataOutput<BillPageCommandOutput?>> PaySavedAsync(Bill bill, PaymentMethod method,
        Customer? customer = null) =>
        new PayCustomerBillCommandHandler(Payments()).HandleAsync(new PayCustomerBillCommand
        {
            BillId = bill.PublicId,
            CustomerId = (customer ?? _customer).PublicId,
            MethodId = method.PublicId
        }, Ct);

    private GatewayEvent Event(GatewayEventTypes type, string objectId, string? reference) =>
        new($"evt_{Guid.NewGuid():N}", type, objectId, _clock.GetUtcNow(), reference);

    private int SavedCharges => _gateways.For(_first).Calls.Count(x => x.Operation == GatewayOperations.ChargeSavedMethod);

    [UnitFact]
    public async Task GivenAPastDueSubscription_WhenTheCustomerPaysItsBillOnThePage_ThenTheBillIsPaidAndItIsActiveAgain()
    {
        // Given
        var bill = await OverdueAsync();
        var subscription = bill.Subscription!;
        var periodStart = subscription.CurrentPeriodStart;

        // When (steps 2 to 4)
        var entry = await EntryAsync(bill);
        var paid = await PayAsync(bill);

        // Then (steps 5 and 6, FR-SB-18)
        Assert.Equal([BillPaymentMessages.CardEntryReady], entry.Messages);
        Assert.Equal(("Pay", 5_000L, "BRL"), (entry.Data!.CardEntry!.Mode, entry.Data.CardEntry.Amount,
            entry.Data.CardEntry.Currency));
        Assert.Equal([BillPaymentMessages.Paid], paid.Messages);
        Assert.Equal(BillState.Paid, paid.Data!.Bill.State);
        Assert.False(paid.Data.Bill.Payable);
        Assert.Equal(SubscriptionState.Active, subscription.State);
        Assert.Equal(periodStart, subscription.CurrentPeriodStart);
        var payment = _payments.Query().Single();
        Assert.Equal((PaymentState.Succeeded, Payment.CustomerAttempt, _first.Id),
            (payment.State, payment.Attempt, payment.PaymentAccount!.Id));
        Assert.Equal([EventTypes.BillPaid, EventTypes.SubscriptionRenewed, EventTypes.SubscriptionReactivated],
            _events.Types);
        Assert.Null(bill.NextRetryAt);
    }

    [UnitFact]
    public async Task GivenASuspendedSubscription_WhenItsBillIsPaid_ThenANewPeriodStartsOnTheDayOfPayment()
    {
        var bill = await OverdueAsync();
        var subscription = bill.Subscription!;
        subscription.Suspend(_clock.GetUtcNow().AddDays(-1), 30);

        var paid = await EnterAndPayAsync(bill);

        Assert.Equal([BillPaymentMessages.Paid], paid.Messages);
        Assert.Equal(SubscriptionState.Active, subscription.State);
        Assert.Equal(_clock.GetUtcNow(), subscription.CurrentPeriodStart);
        Assert.Equal(_clock.GetUtcNow().Day, subscription.AnchorDay);
        Assert.Null(subscription.SuspendedAt);
    }

    [UnitFact]
    public async Task GivenADeclinedCard_WhenTheCustomerPays_ThenNothingElseIsChargedAndAnotherCardMayBeTried()
    {
        var bill = await OverdueAsync();
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.Declined("card_declined"));

        var declined = await EnterAndPayAsync(bill);
        var again = await EnterAndPayAsync(bill);

        Assert.Equal([BillPaymentMessages.Declined], declined.Errors);
        Assert.Equal([BillPaymentMessages.Paid], again.Messages);
        Assert.Equal([PaymentState.Failed, PaymentState.Succeeded], _payments.Query().Select(x => x.State));
        Assert.Equal(PaymentFailureKind.Decline, _payments.Query().First().FailureKind);
        Assert.Equal(EventTypes.PaymentFailed, _events.Types[0]);
        Assert.Equal(0, SavedCharges);
    }

    [UnitFact]
    public async Task GivenACardIssuedInBrazilOnAUsdBill_WhenDeclinedForIt_ThenTheCustomerIsToldWhy()
    {
        var bill = await OverdueAsync();
        First.Script(GatewayOperations.ConfirmCard,
            GatewayResult<CardConfirmation>.Declined(GatewayErrorCodes.CardCurrencyMismatch));

        var declined = await EnterAndPayAsync(bill);

        Assert.Equal([BillPaymentMessages.CardCurrencyMismatch], declined.Errors);
    }

    [UnitTheory]
    [InlineData(true, BillState.Paid)]
    [InlineData(false, BillState.Open)]
    public async Task GivenTheBanksStep_WhenTheCustomerReturns_ThenTheConfirmationIsReadBack(bool succeeded,
        BillState state)
    {
        var bill = await OverdueAsync();
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("pi_secret"));

        var waiting = await EnterAndPayAsync(bill);
        var stillWaiting = await RefreshAsync(bill);
        First.CompleteCustomerStep(bill.PayConfirmationId!, succeeded);
        var returned = await RefreshAsync(bill);

        Assert.Equal([BillPaymentMessages.NeedsCustomer], waiting.Messages);
        Assert.Equal("pi_secret", waiting.Data!.CustomerAction);
        Assert.Equal(BillState.Open, stillWaiting.Data!.Bill.State);
        Assert.Equal(state, bill.State);
        Assert.Equal(succeeded ? PaymentState.Succeeded : PaymentState.Failed, _payments.Query().Single().State);
        Assert.Equal(succeeded, returned.Success);
    }

    [UnitFact]
    public async Task GivenABankStepLeftBehind_WhenTheCustomerStartsAgain_ThenItIsGivenUpAndANewCardMayPay()
    {
        var bill = await OverdueAsync();
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("pi_secret"));
        await EnterAndPayAsync(bill);

        var paid = await EnterAndPayAsync(bill);

        Assert.Equal([BillPaymentMessages.Paid], paid.Messages);
        var (left, used) = (_payments.Query().First(), _payments.Query().Last());
        Assert.True(left.Abandoned);
        Assert.Equal(PaymentState.Succeeded, used.State);
    }

    [UnitFact]
    public async Task GivenAnAbandonedBankStep_WhenTheCompanyConfirmsItLate_ThenItPaysTheBillOrIsOwedBack()
    {
        var open = await OverdueAsync();
        var paidMeanwhile = await OverdueAsync();
        foreach (var bill in new[] { open, paidMeanwhile })
        {
            First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("pi_secret"));
            await EnterAndPayAsync(bill);
            _payments.Query().Single(x => x.Bill == bill).Abandon(_clock.GetUtcNow());
        }

        await EnterAndPayAsync(paidMeanwhile);

        foreach (var bill in new[] { open, paidMeanwhile })
        {
            var abandoned = _payments.Query().First(x => x.Bill == bill);
            await Renewals().ApplyAsync(_first, Event(GatewayEventTypes.PaymentSucceeded, $"pi_late_{bill.Id}", abandoned.PublicId.ToString()), Ct);
        }

        Assert.Equal(BillState.Paid, open.State);
        Assert.Equal(PaymentState.Succeeded, _payments.Query().First(x => x.Bill == open).State);
        var owed = _payments.Query().First(x => x.Bill == paidMeanwhile);
        Assert.Equal(PaymentState.Succeeded, owed.State);
        Assert.NotNull(owed.RefundDueAt);
    }

    [UnitFact]
    public async Task GivenTheFirstAccountCannotShowItsFields_WhenTheCardIsEntered_ThenTheNextAccountOfTheOrderIsUsed()
    {
        var bill = await OverdueAsync();
        First.Script(GatewayOperations.PrepareCardEntry, GatewayResult<CardEntry>.Unavailable("down"));

        var paid = await EnterAndPayAsync(bill);

        Assert.Equal([BillPaymentMessages.Paid], paid.Messages);
        Assert.Equal(_second.Id, _payments.Query().Single().PaymentAccount!.Id);
        Assert.Equal([_first.Id], bill.PayFailedAccountIds);
    }

    [UnitFact]
    public async Task GivenACompanyThatDidNotAct_WhenTheCustomerPays_ThenTheFieldsAreLoadedFromTheNextAccount()
    {
        var bill = await OverdueAsync();
        First.Script(GatewayOperations.ConfirmCard,
            GatewayResult<CardConfirmation>.Unavailable("down", outcomeUnknown: false));

        var failed = await EnterAndPayAsync(bill);
        var entry = await EntryAsync(bill);

        Assert.Equal([BillPaymentMessages.CardAccountFailed], failed.Errors);
        Assert.Equal(PaymentFailureKind.CompanyFailure, _payments.Query().Single().FailureKind);
        Assert.Equal("second", entry.Data!.CardEntry!.Company);
    }

    [UnitFact]
    public async Task GivenEveryCardAccountFailed_WhenTheCardIsEntered_ThenCardPaymentIsUnavailable()
    {
        var bill = await OverdueAsync();
        _gateways.Broken.UnionWith([_first.Id, _second.Id]);

        var entry = await EntryAsync(bill);

        Assert.Equal([BillPaymentMessages.CardUnavailable], entry.Errors);
    }

    [UnitFact]
    public async Task GivenAnOutcomeTheCompanyLeftUnknown_WhenTheCustomerPays_ThenTheBillWaitsAndRefusesAnother()
    {
        var bill = await OverdueAsync();
        First.ScriptActedButUnknown(GatewayOperations.ConfirmCard);

        var waiting = await EnterAndPayAsync(bill);
        var another = await EntryAsync(bill);

        Assert.Equal([BillPaymentMessages.Processing], waiting.Messages);
        Assert.Equal([BillPaymentMessages.PaymentSettling], another.Errors);
        Assert.Equal(PaymentState.Pending, _payments.Query().Single().State);
    }

    [UnitFact]
    public async Task GivenARetryBeingSettled_WhenTheCustomerPays_ThenTheyWaitForIt()
    {
        var bill = await OverdueAsync();
        await _payments.CreateAsync(Payment.Charge(bill, bill.Subscription!.DefaultMethod!, 2, _clock.GetUtcNow()), Ct);

        var entry = await EntryAsync(bill);

        Assert.Equal([BillPaymentMessages.PaymentSettling], entry.Errors);
    }

    [UnitFact]
    public async Task GivenABillPaidVoidOrNotOverdue_WhenTheCustomerPays_ThenEachSaysWhy()
    {
        var paid = await OverdueAsync();
        paid.MarkPaid(_clock.GetUtcNow());
        var voided = await OverdueAsync();
        voided.Void();
        var current = await OverdueAsync();
        current.Subscription!.Renewed(current);

        Assert.Equal([BillPaymentMessages.AlreadyPaid], (await EntryAsync(paid)).Errors);
        Assert.Equal([BillPaymentMessages.NoLongerPayable], (await EntryAsync(voided)).Errors);
        Assert.Equal([BillPaymentMessages.NotOverdue], (await PayAsync(current)).Errors);
        Assert.Equal([BillPaymentMessages.NotFound], (await RefreshAsync(Bill.ForRenewal(current.Subscription!,
            new CheckoutTotals(1, 1, 0, 1), null, s_start, s_start))).Errors);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenTheCustomerPays_ThenTheSellerCannotTakeIt()
    {
        var bill = await OverdueAsync();
        _seller.State = SellerState.Suspended;

        var entry = await EntryAsync(bill);

        Assert.Equal([BillPaymentMessages.SellerCannotTakePayments], entry.Errors);
    }

    [UnitFact]
    public async Task GivenNoCardFieldsLoaded_WhenTheCustomerPays_ThenTheyAreAskedForFirst()
    {
        var bill = await OverdueAsync();

        var noEntry = await PayAsync(bill);
        await EntryAsync(bill);
        var noToken = await PayAsync(bill, " ");

        Assert.Equal([BillPaymentMessages.CardEntryMissing], noEntry.Errors);
        Assert.Equal([BillPaymentMessages.EntryTokenRequired], noToken.Errors);
        Assert.Empty(_payments.Query());
    }

    [UnitFact]
    public async Task GivenASavedCard_WhenTheCustomerPaysInTheirSession_ThenItIsChargedAndTheBillPaid()
    {
        var bill = await OverdueAsync();
        var card = Card(_customer, _second, "pm_new");

        var paid = await PaySavedAsync(bill, card);

        Assert.Equal([BillPaymentMessages.Paid], paid.Messages);
        Assert.Equal(BillState.Paid, bill.State);
        var payment = _payments.Query().Single();
        Assert.Equal((Payment.CustomerAttempt, card), (payment.Attempt, payment.PaymentMethod));
    }

    [UnitTheory]
    [InlineData("declined", BillPaymentMessages.Declined)]
    [InlineData("needs-customer", BillPaymentMessages.SavedCardNeedsDetails)]
    [InlineData("company-failure", BillPaymentMessages.CardUnavailable)]
    public async Task GivenASavedCardThatFails_WhenTheCustomerPays_ThenNothingElseIsChargedAndTheyAreTold(
        string failure, string error)
    {
        var bill = await OverdueAsync();
        var card = Card(_customer, _first, "pm_new");
        First.Script(GatewayOperations.ChargeSavedMethod, failure switch
        {
            "declined" => GatewayResult<GatewayPayment>.Declined("card_declined"),
            "needs-customer" => GatewayResult<GatewayPayment>.NeedsCustomer("pi_secret"),
            _ => GatewayResult<GatewayPayment>.Unavailable("down", outcomeUnknown: false)
        });

        var output = await PaySavedAsync(bill, card);

        Assert.Equal([error], output.Errors);
        Assert.Equal(BillState.Open, bill.State);
        Assert.Equal(PaymentState.Failed, _payments.Query().Single().State);
        Assert.Equal(1, SavedCharges);
    }

    [UnitFact]
    public async Task GivenASavedCardWhoseOutcomeIsPending_WhenTheCustomerPays_ThenTheBillIsPaidOnceItSettles()
    {
        var bill = await OverdueAsync();
        var card = Card(_customer, _first, "pm_new");
        First.Script(GatewayOperations.ChargeSavedMethod, GatewayResult<GatewayPayment>.Succeeded(new GatewayPayment
        {
            PaymentId = "pi_1",
            Amount = new Money(5_000, "BRL"),
            State = GatewayPaymentStates.Pending
        }));

        var waiting = await PaySavedAsync(bill, card);
        await Renewals().ApplyAsync(_first, Event(GatewayEventTypes.PaymentSucceeded, "pi_1", null), Ct);

        Assert.Equal([BillPaymentMessages.Processing], waiting.Messages);
        Assert.Equal(BillState.Paid, bill.State);
    }

    [UnitFact]
    public async Task GivenAnotherCustomersBillOrCard_WhenTheCustomerPays_ThenItIsAsIfItDidNotExist()
    {
        var other = Customer.Create(_seller, "bob@example.com", "Bob", "BR", null, s_start);
        var theirs = await OverdueAsync(other);
        var mine = await OverdueAsync();
        var theirCard = Card(other, _first, "pm_bob");
        var myCard = Card(_customer, _first, "pm_ada");

        var theirBill = await PaySavedAsync(theirs, myCard);
        var theirMethod = await PaySavedAsync(mine, theirCard);

        Assert.Equal([BillPaymentMessages.NotFound], theirBill.Errors);
        Assert.Equal([BillPaymentMessages.MethodNotFound], theirMethod.Errors);
        Assert.Empty(_payments.Query());
    }

    [UnitFact]
    public async Task GivenACustomersFailedPaymentSettledLater_WhenItFails_ThenTheSubscriptionsCardsAreNotCharged()
    {
        var bill = await OverdueAsync();
        First.ScriptActedButUnknown(GatewayOperations.ConfirmCard);
        await EnterAndPayAsync(bill);
        var payment = _payments.Query().Single();

        await Renewals().ApplyAsync(_first, Event(GatewayEventTypes.PaymentFailed, "pi_x", payment.PublicId.ToString()), Ct);

        Assert.Equal(PaymentState.Failed, payment.State);
        Assert.Equal(BillState.Open, bill.State);
        Assert.Equal(0, SavedCharges);
    }

    [UnitFact]
    public async Task GivenAYoungBankStep_WhenTheSettleJobLooks_ThenItIsLeftToTheCustomerForADay()
    {
        var bill = await OverdueAsync();
        First.Script(GatewayOperations.ConfirmCard, GatewayResult<CardConfirmation>.NeedsCustomer("pi_secret"));
        await EnterAndPayAsync(bill);

        var young = await Renewals().PendingAsync(_clock.GetUtcNow(), 10, Ct);
        _clock.Advance(Command.Handlers.Renewals.BankStepTimeout);
        var old = await Renewals().PendingAsync(_clock.GetUtcNow(), 10, Ct);
        await Renewals().SettleCustomerAsync(old.Single(), GatewayPaymentStates.NeedsCustomer, null);

        Assert.Empty(young);
        Assert.True(_payments.Query().Single().Abandoned);
        Assert.Equal(BillState.Open, bill.State);
    }
}
