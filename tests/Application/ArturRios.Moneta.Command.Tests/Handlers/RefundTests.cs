using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Jobs;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>
///     UC-34: an Owner or Admin refunds a payment, in full or in part, through the account that took it, and the
///     company's events settle it (FR-RF-04 – FR-RF-06, FR-RF-08, FR-EM-09); and Moneta refunds a late payment on its
///     own (FR-CK-30).
/// </summary>
public class RefundTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(s_start.AddDays(10));
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<Refund, long> _refunds = new();
    private readonly AsyncFakeRepository<OutgoingEmail, long> _emails = new();
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<FormerMember, long> _formerMembers = new();
    private readonly RecordingOutbox _outbox = new();
    private readonly RecordingEvents _events = new();
    private readonly AccountGateways _gateways = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly PaymentAccount _account;
    private readonly Customer _customer;
    private long _nextId;

    public RefundTests()
    {
        _seller = Seller.Create("Alpha", "BR", s_start.AddYears(-1));
        _account = PaymentAccount.Connect(_seller, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card, PaymentMethodKind.Pix], ["BRL"], _person, s_start);
        _account.Id = 1;
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", null, s_start);
        _members.CreateAsync(Member.Create(_seller, _person, "Bea", "bea@example.com", MemberRole.Admin, s_start))
            .GetAwaiter().GetResult();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private FakePaymentGateway Company => _gateways.For(_account);

    private Refunds Refunds() => new(_payments, _refunds, _emails, _outbox, _gateways, _events,
        new TestTransactions(), _clock);

    private Payment Paid(long amount = 5_000, PaymentKind kind = PaymentKind.Card, DateTimeOffset? at = null,
        Seller? seller = null, bool late = false)
    {
        var owner = seller ?? _seller;
        var product = Product.Create(owner, "Pro", null, ProductKind.Plan, _person, s_start);
        var price = Price.Create(product, new PriceTerms(amount, null, PriceInterval.Monthly, null, false), _person,
            s_start);
        var checkout = Checkout.Open(Integration.Create(owner, "App", _person, s_start), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var customer = seller is null ? _customer : Customer.Create(owner, "ada@example.com", "Ada", "BR", null, s_start);
        var bill = Bill.ForCheckout(checkout, customer, s_start);
        var payment = kind == PaymentKind.Pix
            ? new Payment
            {
                Bill = bill,
                PaymentAccount = _account,
                Method = PaymentKind.Pix,
                IdempotencyKey = Guid.NewGuid(),
                Amount = bill.Total,
                Attempt = 1,
                CreatedAt = s_start
            }
            : Payment.Start(bill, _account, Guid.NewGuid(), s_start);
        payment.Id = ++_nextId;

        if (late)
        {
            payment.SucceedLate($"pi_{_nextId}", at ?? s_start);
        }
        else
        {
            payment.Succeed($"pi_{_nextId}", at ?? s_start);
        }

        _payments.CreateAsync(payment).GetAwaiter().GetResult();

        return payment;
    }

    private Task<DataOutput<RefundCommandOutput?>> RefundAsync(Payment payment, long? amount = null,
        Guid? identity = null) =>
        new RefundPaymentCommandHandler(new SellerAccess(_members, _formerMembers), Refunds()).HandleAsync(
            new RefundPaymentCommand
            {
                SellerId = _seller.PublicId,
                PaymentId = payment.PublicId,
                ActingIdentityId = identity ?? _person,
                Amount = amount
            }, Ct);

    private Task<EventApplication?> NotifyAsync(GatewayEventTypes type, string refundId) =>
        Refunds().ApplyAsync(_account, new GatewayEvent($"evt_{Guid.NewGuid():N}", type, refundId,
            _clock.GetUtcNow(), null), Ct);

    private List<RefundRequest> RefundCalls => [.. Company.Calls.Where(x => x.Operation == GatewayOperations.Refund)
        .Select(x => (RefundRequest)x.Request!)];

    private SettleRefundsJob Job() => new(Refunds(), _clock, NullLogger<SettleRefundsJob>.Instance);

    [UnitFact]
    public async Task GivenACardPayment_WhenAnAdminRefundsPartOfIt_ThenItIsRefundedAndTheCustomerEmailed()
    {
        var payment = Paid();

        var output = await RefundAsync(payment, 1_500);

        Assert.Equal(RefundMessages.Succeeded, output.Messages.Single());
        var refund = Assert.Single(_refunds.Query());
        Assert.Equal((RefundState.Succeeded, 1_500L, RefundKind.Seller, _person.ToString()),
            (refund.State, refund.Amount, refund.Kind, refund.RequestedBy));
        Assert.NotNull(refund.CompanyReference);
        Assert.Equal(3_500, payment.Refundable);
        var call = Assert.Single(RefundCalls);
        Assert.Equal((payment.CompanyReference, 1_500L, "BRL", refund.IdempotencyKey.ToString()),
            (call.PaymentId, call.Amount.Amount, call.Amount.CurrencyCode, call.IdempotencyKey));
        Assert.Equal([EventTypes.RefundSucceeded], _events.Types);
        Assert.Equal((refund.PublicId, payment.PublicId, 1_500L, "BRL", RefundState.Succeeded),
            (output.Data!.Refund.Id, output.Data.Refund.PaymentId, output.Data.Refund.Amount,
                output.Data.Refund.Currency, output.Data.Refund.State));
        Assert.Equal("ada@example.com", Assert.Single(_outbox.Queued).To);
        Assert.Single(_outbox.Tried);
        var change = Assert.Single(_seller.Changes, x => x.RecordKind == ChangeRecordKind.Refund);
        Assert.Equal((ChangeRecordKind.Refund, refund.PublicId, _person), (change.RecordKind, change.RecordId,
            change.Actor));
    }

    [UnitFact]
    public async Task GivenNoAmount_WhenAnAdminRefunds_ThenWhatRemainsIsRefunded()
    {
        var payment = Paid();
        await RefundAsync(payment, 1_000);

        await RefundAsync(payment);

        Assert.Equal([1_000L, 4_000L], _refunds.Query().Select(x => x.Amount).ToList());
        Assert.Equal(0, payment.Refundable);
    }

    [UnitTheory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(5_001)]
    public async Task GivenAnAmountOutsideWhatRemains_WhenAnAdminRefunds_ThenItIsRefusedAndNothingIsAsked(long amount)
    {
        var payment = Paid();

        var output = await RefundAsync(payment, amount);

        Assert.Equal(RefundMessages.AmountInvalid, Assert.Single(output.Errors));
        Assert.Empty(_refunds.Query());
        Assert.Empty(RefundCalls);
    }

    [UnitFact]
    public async Task GivenAPaymentRefundedInFull_WhenAnAdminRefundsAgain_ThenNothingRemains()
    {
        var payment = Paid();
        await RefundAsync(payment);

        var output = await RefundAsync(payment);

        Assert.Equal(RefundMessages.NothingLeft, Assert.Single(output.Errors));
        Assert.Single(RefundCalls);
    }

    [UnitFact]
    public async Task GivenAPixPaymentOlderThan90Days_WhenAnAdminRefunds_ThenThePastTimeLimitIsRefused()
    {
        var payment = Paid(kind: PaymentKind.Pix, at: _clock.GetUtcNow().AddDays(-91));

        var output = await RefundAsync(payment);

        Assert.Equal(RefundMessages.PastTimeLimit, Assert.Single(output.Errors));
        Assert.Empty(RefundCalls);
    }

    [UnitFact]
    public async Task GivenAPixPaymentOf90Days_WhenAnAdminRefunds_ThenItIsRefunded()
    {
        var payment = Paid(kind: PaymentKind.Pix, at: _clock.GetUtcNow().AddDays(-90));

        var output = await RefundAsync(payment);

        Assert.Equal(RefundMessages.Succeeded, output.Messages.Single());
    }

    [UnitFact]
    public async Task GivenTheCompanyRefusesIt_WhenAnAdminRefunds_ThenTheRefundIsFailed()
    {
        var payment = Paid();
        Company.Script(GatewayOperations.Refund, GatewayResult<GatewayRefund>.Declined("charge_disputed", "no"));

        var output = await RefundAsync(payment);

        Assert.Equal(RefundMessages.Declined, Assert.Single(output.Errors));
        Assert.Equal(RefundState.Failed, Assert.Single(_refunds.Query()).State);
        Assert.Equal(5_000, payment.Refundable);
        Assert.Equal([EventTypes.RefundFailed], _events.Types);
    }

    [UnitFact]
    public async Task GivenTheCompanyFailsBeforeActing_WhenAnAdminRefunds_ThenNoRefundIsKeptAndTheyMayTryAgain()
    {
        var payment = Paid();
        Company.Script(GatewayOperations.Refund, GatewayResult<GatewayRefund>.Unavailable("down", false));

        var output = await RefundAsync(payment);
        var again = await RefundAsync(payment);

        Assert.Equal(RefundMessages.CompanyUnavailable, Assert.Single(output.Errors));
        Assert.Equal(RefundMessages.Succeeded, again.Messages.Single());
        Assert.Single(_refunds.Query());
    }

    [UnitFact]
    public async Task GivenNoGatewayForTheAccount_WhenAnAdminRefunds_ThenNoRefundIsKept()
    {
        var payment = Paid();
        _gateways.Broken.Add(_account.Id);

        var output = await RefundAsync(payment);

        Assert.Equal(RefundMessages.CompanyUnavailable, Assert.Single(output.Errors));
        Assert.Empty(_refunds.Query());
    }

    [UnitFact]
    public async Task GivenTheOutcomeIsUnknown_WhenTheJobRuns_ThenTheCompanyIsAskedAgainWithTheSameKeyOnly()
    {
        var payment = Paid();
        Company.ScriptActedButUnknown(GatewayOperations.Refund);

        var output = await RefundAsync(payment);
        var refund = Assert.Single(_refunds.Query());
        Assert.Equal(RefundMessages.Processing, output.Messages.Single());
        Assert.Equal((RefundState.Pending, null), (refund.State, refund.CompanyReference));
        await Job().RunAsync(Ct);
        Assert.Single(RefundCalls);
        _clock.Advance(SettleRefundsJob.RetryDelay);
        await Job().RunAsync(Ct);

        // The fake, as Stripe does, replays the answer it saved under the key: here the lost one.
        Assert.Equal(2, RefundCalls.Count);
        Assert.Single(RefundCalls.Select(x => x.IdempotencyKey).Distinct());
        Assert.Equal((RefundState.Pending, _clock.GetUtcNow()), (refund.State, refund.AskedAt));
        Assert.Empty(_events.Types);
    }

    [UnitFact]
    public async Task GivenTheOutcomeIsUnknown_WhenAnotherRefundIsAsked_ThenItWaits()
    {
        var payment = Paid();
        Company.ScriptActedButUnknown(GatewayOperations.Refund);
        await RefundAsync(payment, 1_000);

        var output = await RefundAsync(payment, 1_000);

        Assert.Equal(RefundMessages.RefundPending, Assert.Single(output.Errors));
        Assert.Single(RefundCalls);
    }

    [UnitFact]
    public async Task GivenAnUnknownOutcomePastTheKeysLifetime_WhenTheJobRuns_ThenItIsNotAskedAgain()
    {
        var payment = Paid();
        Company.ScriptActedButUnknown(GatewayOperations.Refund);
        await RefundAsync(payment);
        _clock.Advance(SettleRefundsJob.AskFor + TimeSpan.FromMinutes(1));

        await Job().RunAsync(Ct);

        Assert.Single(RefundCalls);
        Assert.Equal(RefundState.Pending, Assert.Single(_refunds.Query()).State);
    }

    [UnitFact]
    public async Task GivenTheCompanyAnswersPending_WhenItsSuccessArrives_ThenTheRefundSucceedsOnce()
    {
        var payment = Paid();
        Company.Script(GatewayOperations.Refund, GatewayResult<GatewayRefund>.Succeeded(new GatewayRefund
        {
            RefundId = "re_9",
            PaymentId = payment.CompanyReference!,
            Amount = new Money(5_000, "BRL"),
            State = GatewayRefundStates.Pending
        }));

        var output = await RefundAsync(payment);
        Assert.Equal(RefundMessages.Processing, output.Messages.Single());
        Assert.Empty(_events.Types);
        var first = await NotifyAsync(GatewayEventTypes.RefundSucceeded, "re_9");
        var again = await NotifyAsync(GatewayEventTypes.RefundSucceeded, "re_9");

        Assert.Equal((EventApplication.Applied, EventApplication.Applied), (first, again));
        Assert.Equal(RefundState.Succeeded, Assert.Single(_refunds.Query()).State);
        Assert.Equal([EventTypes.RefundSucceeded], _events.Types);
        Assert.Single(_outbox.Queued);
    }

    [UnitFact]
    public async Task GivenASucceededRefund_WhenTheCompanyReportsItFailed_ThenItIsFailedAndItsAmountRemains()
    {
        var payment = Paid();
        await RefundAsync(payment, 2_000);
        var refund = Assert.Single(_refunds.Query());

        var applied = await NotifyAsync(GatewayEventTypes.RefundFailed, refund.CompanyReference!);

        Assert.Equal(EventApplication.Applied, applied);
        Assert.Equal(RefundState.Failed, refund.State);
        Assert.Equal(5_000, payment.Refundable);
        Assert.Equal([EventTypes.RefundSucceeded, EventTypes.RefundFailed], _events.Types);
    }

    [UnitFact]
    public async Task GivenTheCompanyAnswersFailed_WhenAnAdminRefunds_ThenTheRefundIsFailed()
    {
        var payment = Paid();
        Company.Script(GatewayOperations.Refund, GatewayResult<GatewayRefund>.Succeeded(new GatewayRefund
        {
            RefundId = "re_9",
            PaymentId = payment.CompanyReference!,
            Amount = new Money(5_000, "BRL"),
            State = GatewayRefundStates.Failed
        }));

        var output = await RefundAsync(payment);

        Assert.Equal(RefundMessages.Failed, Assert.Single(output.Errors));
        Assert.Equal(RefundState.Failed, Assert.Single(_refunds.Query()).State);
        Assert.Equal([EventTypes.RefundFailed], _events.Types);
        Assert.Empty(_outbox.Queued);
    }

    [UnitFact]
    public async Task GivenARefundEventMonetaDidNotAskFor_WhenRead_ThenItIsNotHandled()
    {
        var applied = await NotifyAsync(GatewayEventTypes.RefundSucceeded, "re_dashboard");

        Assert.Equal(EventApplication.Unhandled, applied);
    }

    [UnitFact]
    public async Task GivenARefundStillUnanswered_WhenAnEventNamesAnUnknownRefund_ThenItIsReadLater()
    {
        var payment = Paid();
        Company.ScriptActedButUnknown(GatewayOperations.Refund);
        await RefundAsync(payment);

        var applied = await NotifyAsync(GatewayEventTypes.RefundSucceeded, "re_unknown");

        Assert.Equal(EventApplication.Later, applied);
    }

    [UnitFact]
    public async Task GivenAnotherKindOfEvent_WhenRead_ThenRefundsLeaveItToOthers()
    {
        var applied = await NotifyAsync(GatewayEventTypes.PaymentSucceeded, "pi_1");

        Assert.Null(applied);
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyRefund_ThenTheirRoleForbidsIt()
    {
        var payment = Paid();
        var viewer = Guid.NewGuid();
        await _members.CreateAsync(Member.Create(_seller, viewer, "Cy", "cy@example.com", MemberRole.Viewer, s_start),
            Ct);

        var output = await RefundAsync(payment, identity: viewer);

        Assert.Equal(SellerAccessMessages.RoleForbids, Assert.Single(output.Errors));
        Assert.Empty(RefundCalls);
    }

    [UnitFact]
    public async Task GivenAnotherSellersPayment_WhenAnAdminRefunds_ThenItIsNotFound()
    {
        var payment = Paid(seller: Seller.Create("Beta", "BR", s_start.AddYears(-1)));

        var output = await RefundAsync(payment);

        Assert.Equal(RefundMessages.PaymentNotFound, Assert.Single(output.Errors));
        Assert.Empty(RefundCalls);
    }

    [UnitFact]
    public async Task GivenALatePayment_WhenTheJobRuns_ThenItIsRefundedInFullOnce()
    {
        var payment = Paid(late: true);

        await Job().RunAsync(Ct);
        await Job().RunAsync(Ct);

        var refund = Assert.Single(_refunds.Query());
        Assert.Equal((RefundKind.Automatic, Refund.ByApi, 5_000L, RefundState.Succeeded),
            (refund.Kind, refund.RequestedBy, refund.Amount, refund.State));
        Assert.Single(RefundCalls);
        Assert.DoesNotContain(_seller.Changes, x => x.RecordKind == ChangeRecordKind.Refund);
    }

    [UnitFact]
    public async Task GivenALatePaymentsRefundRefused_WhenTheJobRunsAgain_ThenItIsLeftToTheSeller()
    {
        Paid(late: true);
        Company.Script(GatewayOperations.Refund, GatewayResult<GatewayRefund>.Declined("expired", "no"));

        await Job().RunAsync(Ct);
        await Job().RunAsync(Ct);

        Assert.Single(RefundCalls);
        Assert.Equal(RefundState.Failed, Assert.Single(_refunds.Query()).State);
    }

    [UnitFact]
    public async Task GivenALatePaymentsCompanyFailsBeforeActing_WhenTheJobRunsAgain_ThenItIsAskedAgain()
    {
        Paid(late: true);
        Company.Script(GatewayOperations.Refund, GatewayResult<GatewayRefund>.Unavailable("down", false));

        await Job().RunAsync(Ct);
        await Job().RunAsync(Ct);

        Assert.Equal(2, RefundCalls.Count);
        Assert.Equal(RefundState.Succeeded, Assert.Single(_refunds.Query()).State);
    }
}
