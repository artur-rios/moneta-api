using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Jobs;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>UC-36 steps 1 and 2, AF-05: every paid bill gets a receipt, emailed to the customer (FR-IV-03, FR-IV-04).</summary>
public class ReceiptIssueTests
{
    private static readonly DateTimeOffset s_start = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(s_start.AddDays(1));
    private readonly AsyncFakeRepository<Bill, long> _bills = new();
    private readonly AsyncFakeRepository<Payment, long> _payments = new();
    private readonly AsyncFakeRepository<Receipt, long> _receipts = new();
    private readonly AsyncFakeRepository<Seller, long> _sellers = new();
    private readonly AsyncFakeRepository<OutgoingEmail, long> _emails = new();
    private readonly RecordingOutbox _outbox = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;

    public ReceiptIssueTests()
    {
        _seller = Seller.Create("Alpha", "BR", s_start.AddYears(-1));
        _sellers.CreateAsync(_seller).GetAwaiter().GetResult();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IssueReceiptsJob Job(ITransactions? transactions = null) => new(
        new Receipts(_bills, _payments, _receipts, _sellers, _emails, _outbox, transactions ?? new TestTransactions(),
            _clock), NullLogger<IssueReceiptsJob>.Instance);

    private Bill Bill(Seller? seller = null, bool paid = true, string? email = "ada@example.com",
        string country = "BR")
    {
        var owner = seller ?? _seller;
        var product = Product.Create(owner, "Pro", null, ProductKind.Plan, _person, s_start);
        var price = Price.Create(product, new PriceTerms(5_000, null, PriceInterval.Monthly, null, false), _person,
            s_start);
        var checkout = Checkout.Open(Integration.Create(owner, "App", _person, s_start), new CheckoutTerms(price, 1,
            null, null, "ada@example.com", null, new Dictionary<string, string>(), "https://app.example.com/ok",
            "https://app.example.com/back", s_start.AddHours(2)), s_start);
        checkout.SetCustomerDetails("ada@example.com", "Ada", "BR", null);
        var customer = Customer.Create(owner, email ?? "x@example.com", "Ada", country, null, s_start);

        if (email is null)
        {
            typeof(Customer).GetProperty(nameof(Customer.Email))!.SetValue(customer, null);
        }

        var bill = Domain.Entities.Bill.ForCheckout(checkout, customer, s_start);
        var account = PaymentAccount.Connect(owner, "stripe", "creds", 1, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, s_start);
        var method = PaymentMethod.Card(customer, account, "pm_1", "cus_1", "visa", "4242", 12, 2030, "BR", s_start);
        var failed = Payment.Charge(bill, method, 1, s_start);
        failed.Fail(PaymentFailureKind.Decline, "card_declined", "pi_0", s_start);
        _payments.CreateAsync(failed).GetAwaiter().GetResult();

        if (paid)
        {
            var payment = Payment.Charge(bill, method, 2, s_start);
            payment.Succeed("pi_1", s_start);
            _payments.CreateAsync(payment).GetAwaiter().GetResult();
            bill.MarkPaid(s_start);
        }

        _bills.CreateAsync(bill).GetAwaiter().GetResult();

        return bill;
    }

    [UnitFact]
    public async Task GivenAPaidBill_WhenTheJobRuns_ThenItsReceiptIsIssuedOnceAndEmailed()
    {
        var bill = Bill();

        await Job().RunAsync(Ct);
        await Job().RunAsync(Ct);

        var receipt = Assert.Single(_receipts.Query());
        Assert.Equal((bill, 1L, _clock.GetUtcNow()), (receipt.Bill, receipt.Number, receipt.IssuedAt));
        Assert.Equal(2L, _seller.NextReceiptNumber);
        Assert.Equal(("visa", "4242"), (receipt.Read().Payment!.CardBrand, receipt.Read().Payment!.CardLast4));
        var email = Assert.Single(_outbox.Queued);
        Assert.Equal(("ada@example.com", "Alpha: recibo nº 1"), (email.To, email.Subject));
        Assert.Contains("R$ 50,00", email.Body);
        Assert.Single(_emails.Query());
        Assert.Single(_outbox.Tried);
    }

    [UnitFact]
    public async Task GivenACustomerAbroad_WhenTheirReceiptIsIssued_ThenItIsEmailedInEnglish()
    {
        Bill(country: "US");

        await Job().RunAsync(Ct);

        var email = Assert.Single(_outbox.Queued);
        Assert.Equal("Alpha: receipt no. 1", email.Subject);
        Assert.Contains("BRL 50.00", email.Body);
    }

    [UnitFact]
    public async Task GivenBillsOfTwoSellers_WhenTheJobRuns_ThenEachSellersReceiptsStartAtOne()
    {
        var other = Seller.Create("Beta", "BR", s_start.AddYears(-1));
        await _sellers.CreateAsync(other, Ct);
        Bill();
        Bill();
        Bill(other);

        await Job().RunAsync(Ct);

        Assert.Equal([1L, 2L], _receipts.Query().Where(x => x.Seller == _seller).Select(x => x.Number).Order());
        Assert.Equal([1L], _receipts.Query().Where(x => x.Seller == other).Select(x => x.Number));
    }

    [UnitFact]
    public async Task GivenAnOpenBill_WhenTheJobRuns_ThenItHasNoReceipt()
    {
        Bill(paid: false);

        await Job().RunAsync(Ct);

        Assert.Empty(_receipts.Query());
        Assert.Empty(_outbox.Queued);
    }

    [UnitFact]
    public async Task GivenACustomerWithNoEmail_WhenTheJobRuns_ThenTheReceiptIsKeptForTheCustomerArea()
    {
        Bill(email: null);

        await Job().RunAsync(Ct);

        Assert.Single(_receipts.Query());
        Assert.Empty(_outbox.Queued);
    }

    [UnitFact]
    public async Task GivenTheReceiptCannotBeSaved_WhenTheJobRuns_ThenNoEmailIsSentAndTheBillWaits()
    {
        Bill();

        await Job(new FailedTransactions()).RunAsync(Ct);

        Assert.Empty(_outbox.Tried);
    }
}
