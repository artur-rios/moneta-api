using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Jobs;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>UC-24: a checkout is paid by manual Pix, and an Owner or Admin confirms or rejects the payment.</summary>
public class ManualPixPaymentsTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private const string PixKey = "52998224725";

    private readonly Guid _owner = Guid.NewGuid();

    /// <summary>A seller whose Owner turned manual Pix on, with no payment account, and a checkout of its product.</summary>
    private async Task<Checkout> CheckoutAsync(WebApiHost<Program> server, ProductKind kind = ProductKind.Plan,
        bool on = true, bool pixAccount = false)
    {
        var now = DateTimeOffset.UtcNow;
        var seller = Seller.Create($"Pix {Guid.NewGuid():N}"[..24], "BR", now);
        Member.Create(seller, _owner, "Olga", $"olga-{Guid.NewGuid():N}@example.com", MemberRole.Owner, now);
        var integration = Integration.Create(seller, "App", _owner, now);
        var product = Product.Create(seller, "Pro", "The pro plan", kind, _owner, now);
        var price = Price.Create(product, new PriceTerms(1000, 300, kind == ProductKind.Plan ? PriceInterval.Monthly : null,
            null, false), _owner, now);
        var checkout = Checkout.Open(integration, new CheckoutTerms(price, 1, null, null, "ada@example.com", "user-42",
            new Dictionary<string, string> { ["plan"] = "pro" }, "https://app.example.com/ok",
            "https://app.example.com/back", now.AddHours(2)), now);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        context.Integrations.Add(integration);
        context.Products.Add(product);
        context.Prices.Add(price);
        context.Checkouts.Add(checkout);
        await context.SaveChangesAsync(Token);

        var manualPix = ManualPix.TurnOnFor(seller, PixKey, "José Conceição", "São Paulo", _owner, now);

        if (!on)
        {
            manualPix.TurnOff(_owner, now);
        }

        context.ManualPixes.Add(manualPix);

        if (pixAccount)
        {
            // As UC-21 will connect one: an active account in the seller's Pix order for BRL.
            var account = PaymentAccount.Connect(seller, "fake", "creds", 1, new Dictionary<string, string>(),
                [PaymentMethodKind.Card, PaymentMethodKind.Pix], ["BRL"], _owner, now);
            context.PaymentAccounts.Add(account);
            await context.SaveChangesAsync(Token);
            context.PaymentOrderEntries.Add(new PaymentOrderEntry
            {
                SellerId = seller.Id,
                Method = PaymentMethodKind.Pix,
                Currency = "BRL",
                PaymentAccount = account,
                Position = 1
            });
        }

        await context.SaveChangesAsync(Token);

        // The setup is not part of what a test reads in the seller's history.
        await context.ChangeEntries.Where(x => x.SellerId == seller.Id).ExecuteDeleteAsync(Token);

        return checkout;
    }

    private async Task<Guid> MemberAsync(WebApiHost<Program> server, Seller seller, MemberRole role)
    {
        var identity = Guid.NewGuid();

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var stored = await context.Sellers.SingleAsync(x => x.Id == seller.Id, Token);
        Member.Create(stored, identity, "Mel", $"mel-{Guid.NewGuid():N}@example.com", role, DateTimeOffset.UtcNow);
        await context.SaveChangesAsync(Token);

        return identity;
    }

    private static Task SuspendAsync(WebApiHost<Program> server, Seller seller) =>
        QueryDatabaseAsync(server, context => context.Sellers.Where(x => x.Id == seller.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(s => s.State, SellerState.Suspended), Token));

    private Task<HttpResponseMessage> SendAsync(WebApiHost<Program> server, HttpMethod method, string path,
        object? body = null, Guid? person = null, bool anonymous = false)
    {
        var request = new HttpRequestMessage(method, path);

        if (!anonymous && person is { } identity)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.IssueToken(identity));
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return server.Client.SendAsync(request, Token);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static string[] Errors(JsonElement envelope) =>
        [.. envelope.GetProperty("errors").EnumerateArray().Select(error => error.GetString()!)];

    private static string[] Messages(JsonElement envelope) =>
        [.. envelope.GetProperty("messages").EnumerateArray().Select(message => message.GetString()!)];

    private async Task<JsonElement> PageAsync(WebApiHost<Program> server, Checkout checkout) =>
        (await JsonAsync(await SendAsync(server, HttpMethod.Get, $"/api/checkouts/{checkout.PublicId}")))
        .GetProperty("data").GetProperty("checkout");

    private Task<HttpResponseMessage> DetailsAsync(WebApiHost<Program> server, Checkout checkout,
        string country = "BR") => SendAsync(server, HttpMethod.Put, $"/api/checkouts/{checkout.PublicId}/customer",
        new { email = "Ada@Example.com", name = "Ada Lovelace", billingCountry = country });

    /// <summary>Step 3: the customer chooses Pix on the checkout page.</summary>
    private Task<HttpResponseMessage> ChooseAsync(WebApiHost<Program> server, Checkout checkout) =>
        SendAsync(server, HttpMethod.Post, $"/api/checkouts/{checkout.PublicId}/payments", new { method = "ManualPix" });

    private Task<HttpResponseMessage> ListAsync(WebApiHost<Program> server, Checkout checkout, Guid? person = null) =>
        SendAsync(server, HttpMethod.Get, $"/api/sellers/{checkout.Seller.PublicId}/manual-pix-payments",
            person: person ?? _owner);

    private Task<HttpResponseMessage> AnswerAsync(WebApiHost<Program> server, Guid sellerId, Guid paymentId,
        string answer, Guid? person = null, bool anonymous = false) =>
        SendAsync(server, HttpMethod.Post, $"/api/sellers/{sellerId}/manual-pix-payments/{paymentId}/{answer}",
            person: person ?? _owner, anonymous: anonymous);

    private Task<HttpResponseMessage> ConfirmAsync(WebApiHost<Program> server, Checkout checkout, Guid paymentId,
        Guid? person = null) => AnswerAsync(server, checkout.Seller.PublicId, paymentId, "confirm", person);

    private Task<HttpResponseMessage> RejectAsync(WebApiHost<Program> server, Checkout checkout, Guid paymentId,
        Guid? person = null) => AnswerAsync(server, checkout.Seller.PublicId, paymentId, "reject", person);

    /// <summary>Steps 1 to 4: the customer gave their details and chose Pix; the payment waits.</summary>
    private async Task<Payment> WaitingAsync(WebApiHost<Program> server, Checkout checkout)
    {
        Assert.Equal(HttpStatusCode.OK, (await DetailsAsync(server, checkout)).StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, (await ChooseAsync(server, checkout)).StatusCode);

        return Assert.Single(await PaymentsAsync(server, checkout));
    }

    private static Task<List<Payment>> PaymentsAsync(WebApiHost<Program> server, Checkout checkout) =>
        QueryDatabaseAsync(server, context => context.Payments.AsNoTracking().Include(x => x.Bill)
            .Where(x => x.Bill.SellerId == checkout.SellerId).OrderBy(x => x.Id).ToListAsync(Token));

    private static Task<Checkout> StoredAsync(WebApiHost<Program> server, Checkout checkout) =>
        QueryDatabaseAsync(server, context => context.Checkouts.AsNoTracking().Include(x => x.Subscription)
            .ThenInclude(x => x!.DefaultMethod).Include(x => x.Bill).Include(x => x.Customer)
            .SingleAsync(x => x.Id == checkout.Id, Token));

    private static Task<List<string>> EventsAsync(WebApiHost<Program> server, Checkout checkout) =>
        QueryDatabaseAsync(server, context => context.Events.AsNoTracking().Where(x => x.SellerId == checkout.SellerId)
            .OrderBy(x => x.Id).Select(x => x.Type).ToListAsync(Token));

    private static Task<List<ChangeEntry>> HistoryAsync(WebApiHost<Program> server, Checkout checkout) =>
        QueryDatabaseAsync(server, context => context.ChangeEntries.AsNoTracking()
            .Where(x => x.SellerId == checkout.SellerId && x.RecordKind == ChangeRecordKind.ManualPixPayment)
            .OrderBy(x => x.Id).ToListAsync(Token));

    private static async Task ExpireAsync(WebApiHost<Program> server)
    {
        await using var scope = server.Services.CreateAsyncScope();
        await new ExpireCheckoutsJob(scope.ServiceProvider.GetRequiredService<CheckoutPages>(),
            scope.ServiceProvider.GetRequiredService<CheckoutEndings>(),
            new FakeTimeProvider(DateTimeOffset.UtcNow.AddHours(3)),
            NullLogger<ExpireCheckoutsJob>.Instance).RunAsync(Token);
    }

    /// <summary>The BR Code's fields by their two-digit identifiers, after checking its CRC.</summary>
    private static Dictionary<string, string> Fields(string code)
    {
        Assert.Equal(code[^4..], BrCode.Crc16(code[..^4]));
        var fields = new Dictionary<string, string>();

        for (var at = 0; at < code.Length;)
        {
            var length = int.Parse(code.AsSpan(at + 2, 2));
            fields[code.Substring(at, 2)] = code.Substring(at + 4, length);
            at += 4 + length;
        }

        return fields;
    }

    private static string? State(string change) =>
        JsonDocument.Parse(change).RootElement.GetProperty("state").GetString();

    private static bool ReturnOutsideMoneta(string change) =>
        JsonDocument.Parse(change).RootElement.GetProperty("returnOutsideMoneta").GetBoolean();

    private async Task AssertStillWaitingAsync(WebApiHost<Program> server, Checkout checkout)
    {
        var payment = Assert.Single(await PaymentsAsync(server, checkout));
        Assert.Equal((PaymentState.Pending, null, null), (payment.State, payment.ConfirmedBy, payment.SettledAt));
        var stored = await StoredAsync(server, checkout);
        Assert.Equal(CheckoutState.Processing, stored.State);
        Assert.Null(stored.Subscription);
        Assert.Empty(await EventsAsync(server, checkout));
        Assert.Empty(await HistoryAsync(server, checkout));
    }

    // Main flow.

    [FunctionalFact]
    public async Task GivenManualPixOn_WhenTheCustomerPaysByPixAndAnOwnerConfirms_ThenTheCheckoutIsPaidAndThePlanStarts()
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server);

        // When: steps 1 to 4
        var before = await PageAsync(server, checkout);
        var details = await DetailsAsync(server, checkout);
        var chosen = await ChooseAsync(server, checkout);
        var waiting = await PageAsync(server, checkout);

        // Then: the page offered Pix, and now shows the code of a Pending payment
        Assert.False(before.GetProperty("manualPixOffered").GetBoolean());
        Assert.True((await JsonAsync(details)).GetProperty("data").GetProperty("checkout").GetProperty("manualPixOffered")
            .GetBoolean());
        Assert.Equal(HttpStatusCode.Accepted, chosen.StatusCode);
        var answer = await JsonAsync(chosen);
        Assert.Equal([CheckoutPageMessages.ManualPixWaiting], Messages(answer));
        Assert.Equal("Processing", waiting.GetProperty("state").GetString());
        Assert.False(waiting.GetProperty("manualPixOffered").GetBoolean());
        var pending = Assert.Single(await PaymentsAsync(server, checkout));
        Assert.Equal((PaymentKind.ManualPix, PaymentState.Pending, 1000L, null),
            (pending.Method, pending.State, pending.Amount, pending.PaymentAccountId));
        var shown = waiting.GetProperty("manualPix");
        Assert.Equal(shown.GetRawText(),
            answer.GetProperty("data").GetProperty("checkout").GetProperty("manualPix").GetRawText());
        Assert.Equal((pending.CompanyReference, 1000L),
            (shown.GetProperty("reference").GetString(), shown.GetProperty("amount").GetInt64()));
        var fields = Fields(shown.GetProperty("code").GetString()!);
        Assert.Equal(("01", $"0014br.gov.bcb.pix0111{PixKey}", "0000", "986", "10.00", "BR", "Jose Conceicao", "Sao Paulo"),
            (fields["00"], fields["26"], fields["52"], fields["53"], fields["54"], fields["58"], fields["59"], fields["60"]));
        Assert.Equal($"0510{pending.CompanyReference}", fields["62"]);
        Assert.Empty(await EventsAsync(server, checkout));

        // When: step 6, the seller area lists it; step 7, the Owner confirms it
        var listed = await ListAsync(server, checkout);
        var confirmed = await ConfirmAsync(server, checkout, pending.PublicId);
        var after = await PageAsync(server, checkout);
        var emptied = await ListAsync(server, checkout);

        // Then
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        var row = Assert.Single((await JsonAsync(listed)).GetProperty("data").GetProperty("payments").EnumerateArray());
        Assert.Equal((pending.PublicId, 1000L, "BRL", pending.CompanyReference, "Pending", "Ada Lovelace",
                "ada@example.com", "Pro", "Processing", false),
            (row.GetProperty("id").GetGuid(), row.GetProperty("amount").GetInt64(),
                row.GetProperty("currency").GetString(), row.GetProperty("reference").GetString(),
                row.GetProperty("state").GetString(), row.GetProperty("customerName").GetString(),
                row.GetProperty("customerEmail").GetString(), row.GetProperty("productName").GetString(),
                row.GetProperty("checkoutState").GetString(), row.GetProperty("returnOutsideMoneta").GetBoolean()));
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var envelope = await JsonAsync(confirmed);
        Assert.Equal([ManualPixPaymentMessages.Confirmed], Messages(envelope));
        var data = envelope.GetProperty("data").GetProperty("payment");
        Assert.Equal(("Succeeded", "Paid", false), (data.GetProperty("state").GetString(),
            data.GetProperty("checkoutState").GetString(), data.GetProperty("returnOutsideMoneta").GetBoolean()));
        Assert.Equal("Paid", after.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, after.GetProperty("manualPix").ValueKind);
        Assert.Empty((await JsonAsync(emptied)).GetProperty("data").GetProperty("payments").EnumerateArray());

        var stored = await StoredAsync(server, checkout);
        Assert.Equal((SubscriptionState.Active, null, BillState.Paid, "ada@example.com", "user-42"),
            (stored.Subscription!.State, stored.Subscription.DefaultMethod, stored.Bill!.State,
                stored.Customer!.NormalizedEmail, stored.Customer.Reference));
        var payment = Assert.Single(await PaymentsAsync(server, checkout));
        Assert.Equal((PaymentState.Succeeded, _owner, null), (payment.State, payment.ConfirmedBy, payment.RefundDueAt));
        Assert.NotNull(payment.SettledAt);
        Assert.Equal([EventTypes.CheckoutPaid, EventTypes.SubscriptionCreated], await EventsAsync(server, checkout));
        var change = Assert.Single(await HistoryAsync(server, checkout));
        Assert.Equal((payment.PublicId, _owner), (change.RecordId, change.Actor));
        Assert.Equal(("Pending", "Succeeded", false),
            (State(change.Before!), State(change.After!), ReturnOutsideMoneta(change.After!)));
    }

    [FunctionalFact]
    public async Task GivenAPendingPaymentOfAOneOffProduct_WhenAnAdminConfirmsIt_ThenThePaidBillIsRecorded()
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server, ProductKind.OneOff);
        var pending = await WaitingAsync(server, checkout);
        var admin = await MemberAsync(server, checkout.Seller, MemberRole.Admin);

        // When
        var confirmed = await ConfirmAsync(server, checkout, pending.PublicId, admin);

        // Then
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var stored = await StoredAsync(server, checkout);
        Assert.Equal((CheckoutState.Paid, BillState.Paid), (stored.State, stored.Bill!.State));
        Assert.Null(stored.Subscription);
        Assert.Equal(admin, Assert.Single(await PaymentsAsync(server, checkout)).ConfirmedBy);
        Assert.Equal([EventTypes.CheckoutPaid, EventTypes.BillPaid], await EventsAsync(server, checkout));
    }

    // AF-01.

    [FunctionalTheory]
    [InlineData("off")]
    [InlineData("usd")]
    [InlineData("pix-account")]
    public async Task GivenManualPixOffOrUsdOrAPixAccount_WhenTheCustomerChoosesPix_ThenItIsNotOfferedAndNothingStarts(
        string reason)
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server, on: reason != "off", pixAccount: reason == "pix-account");
        var details = await DetailsAsync(server, checkout, reason == "usd" ? "US" : "BR");

        // When
        var page = await PageAsync(server, checkout);
        var chosen = await ChooseAsync(server, checkout);

        // Then
        Assert.Equal(HttpStatusCode.OK, details.StatusCode);
        Assert.Equal(reason == "usd" ? "USD" : "BRL", page.GetProperty("currency").GetString());
        Assert.False(page.GetProperty("manualPixOffered").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict, chosen.StatusCode);
        Assert.Equal([CheckoutPageMessages.ManualPixNotOffered], Errors(await JsonAsync(chosen)));
        Assert.Empty(await PaymentsAsync(server, checkout));
        var stored = await StoredAsync(server, checkout);
        Assert.Equal(CheckoutState.Open, stored.State);
        Assert.Null(stored.Bill);
        Assert.Null(stored.Customer);
    }

    [FunctionalFact]
    public async Task GivenAMethodNoReleaseTakesYet_WhenTheCustomerChoosesIt_ThenItIsAConflictAndNothingStarts()
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server);
        await DetailsAsync(server, checkout);

        // When
        var chosen = await SendAsync(server, HttpMethod.Post, $"/api/checkouts/{checkout.PublicId}/payments",
            new { method = "Pix" });

        // Then
        Assert.Equal(HttpStatusCode.Conflict, chosen.StatusCode);
        Assert.Equal([CheckoutPageMessages.MethodNotOffered], Errors(await JsonAsync(chosen)));
        Assert.Empty(await PaymentsAsync(server, checkout));
    }

    // AF-02.

    [FunctionalFact]
    public async Task GivenAPendingPayment_WhenAnOwnerRejectsIt_ThenItFailsAndTheCheckoutMayBePaidAgain()
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server);
        var pending = await WaitingAsync(server, checkout);

        // When
        var rejected = await RejectAsync(server, checkout, pending.PublicId);
        var page = await PageAsync(server, checkout);

        // Then
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        var envelope = await JsonAsync(rejected);
        Assert.Equal([ManualPixPaymentMessages.Rejected], Messages(envelope));
        Assert.Equal("Failed", envelope.GetProperty("data").GetProperty("payment").GetProperty("state").GetString());
        var failed = Assert.Single(await PaymentsAsync(server, checkout));
        Assert.Equal((PaymentState.Failed, _owner, Payment.RejectedReason),
            (failed.State, failed.ConfirmedBy, failed.FailureReason));
        Assert.Equal(("Failed", Payment.RejectedReason, true),
            (page.GetProperty("state").GetString(), page.GetProperty("failureCode").GetString(),
                page.GetProperty("manualPixOffered").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, page.GetProperty("manualPix").ValueKind);
        Assert.Null((await StoredAsync(server, checkout)).Subscription);
        Assert.Equal([EventTypes.CheckoutFailed], await EventsAsync(server, checkout));
        Assert.Equal("Failed", State(Assert.Single(await HistoryAsync(server, checkout)).After!));

        // When: the customer pays again, and this time the money is found
        var again = await ChooseAsync(server, checkout);
        var payments = await PaymentsAsync(server, checkout);
        var confirmed = await ConfirmAsync(server, checkout, payments[1].PublicId);

        // Then
        Assert.Equal(HttpStatusCode.Accepted, again.StatusCode);
        Assert.Equal(2, payments.Count);
        Assert.Equal((PaymentState.Failed, BillState.Void, PaymentState.Pending, BillState.Open),
            (payments[0].State, payments[0].Bill.State, payments[1].State, payments[1].Bill.State));
        Assert.NotEqual(payments[0].CompanyReference, payments[1].CompanyReference);
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.Equal(CheckoutState.Paid, (await StoredAsync(server, checkout)).State);
    }

    // AF-03.

    [FunctionalFact]
    public async Task GivenAViewer_WhenTheyConfirmOrReject_ThenItIsForbiddenAndNothingChangesButTheyReadTheList()
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server);
        var pending = await WaitingAsync(server, checkout);
        var viewer = await MemberAsync(server, checkout.Seller, MemberRole.Viewer);

        // When
        var confirmed = await ConfirmAsync(server, checkout, pending.PublicId, viewer);
        var rejected = await RejectAsync(server, checkout, pending.PublicId, viewer);
        var listed = await ListAsync(server, checkout, viewer);

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, confirmed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        Assert.Equal([SellerAccessMessages.RoleForbids], Errors(await JsonAsync(confirmed)));
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.Single((await JsonAsync(listed)).GetProperty("data").GetProperty("payments").EnumerateArray());
        await AssertStillWaitingAsync(server, checkout);
    }

    // AF-04.

    [FunctionalFact]
    public async Task GivenAPaymentOfAnotherSellerOrNone_WhenConfirmedOrRejected_ThenItIsNotFoundAndNothingChanges()
    {
        // Given: another seller, whose Owner is the same person, and a stranger to both
        var server = StartServer();
        var checkout = await CheckoutAsync(server);
        var pending = await WaitingAsync(server, checkout);
        var other = await CheckoutAsync(server);
        var stranger = Guid.NewGuid();

        foreach (var answer in new[] { "confirm", "reject" })
        {
            // When
            var otherSellers = await AnswerAsync(server, other.Seller.PublicId, pending.PublicId, answer);
            var unknown = await AnswerAsync(server, checkout.Seller.PublicId, Guid.NewGuid(), answer);
            var notAMember = await AnswerAsync(server, checkout.Seller.PublicId, pending.PublicId, answer, stranger);
            var anonymous = await AnswerAsync(server, checkout.Seller.PublicId, pending.PublicId, answer,
                anonymous: true);

            // Then
            Assert.Equal(HttpStatusCode.NotFound, otherSellers.StatusCode);
            Assert.Equal([ManualPixPaymentMessages.NotFound], Errors(await JsonAsync(otherSellers)));
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
            Assert.Equal([ManualPixPaymentMessages.NotFound], Errors(await JsonAsync(unknown)));
            Assert.Equal(HttpStatusCode.NotFound, notAMember.StatusCode);
            Assert.Equal([SellerAccessMessages.NotFound], Errors(await JsonAsync(notAMember)));
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        }

        var strangersList = await ListAsync(server, checkout, stranger);
        var othersList = await ListAsync(server, other);
        Assert.Equal(HttpStatusCode.NotFound, strangersList.StatusCode);
        Assert.Empty((await JsonAsync(othersList)).GetProperty("data").GetProperty("payments").EnumerateArray());
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(server, HttpMethod.Get,
            $"/api/sellers/{checkout.Seller.PublicId}/manual-pix-payments")).StatusCode);
        await AssertStillWaitingAsync(server, checkout);
    }

    // AF-05.

    [FunctionalTheory]
    [InlineData("confirm")]
    [InlineData("reject")]
    public async Task GivenAPaymentAlreadyAnswered_WhenConfirmedOrRejectedAgain_ThenItIsAConflictAndNothingChanges(
        string first)
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server);
        var pending = await WaitingAsync(server, checkout);
        Assert.Equal(HttpStatusCode.OK,
            (await AnswerAsync(server, checkout.Seller.PublicId, pending.PublicId, first)).StatusCode);
        var admin = await MemberAsync(server, checkout.Seller, MemberRole.Admin);
        var settled = Assert.Single(await PaymentsAsync(server, checkout));
        var events = await EventsAsync(server, checkout);

        // When
        var confirmed = await ConfirmAsync(server, checkout, pending.PublicId, admin);
        var rejected = await RejectAsync(server, checkout, pending.PublicId, admin);

        // Then
        Assert.Equal(HttpStatusCode.Conflict, confirmed.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        Assert.Equal([ManualPixPaymentMessages.AlreadySettled], Errors(await JsonAsync(confirmed)));
        Assert.Equal([ManualPixPaymentMessages.AlreadySettled], Errors(await JsonAsync(rejected)));
        var after = Assert.Single(await PaymentsAsync(server, checkout));
        Assert.Equal((settled.State, settled.ConfirmedBy, settled.SettledAt),
            (after.State, after.ConfirmedBy, after.SettledAt));
        Assert.Equal(first == "confirm" ? CheckoutState.Paid : CheckoutState.Failed,
            (await StoredAsync(server, checkout)).State);
        Assert.Equal(events, await EventsAsync(server, checkout));
        Assert.Single(await HistoryAsync(server, checkout));
    }

    [FunctionalTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenTwoMembersAnsweringAtOnce_WhenBothConfirm_ThenOneIsAnsweredAndTheOtherIsAConflict(
        bool expired)
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server);
        var pending = await WaitingAsync(server, checkout);
        var admin = await MemberAsync(server, checkout.Seller, MemberRole.Admin);

        if (expired)
        {
            await ExpireAsync(server);
        }

        // When
        var answers = await Task.WhenAll(ConfirmAsync(server, checkout, pending.PublicId),
            ConfirmAsync(server, checkout, pending.PublicId, admin));

        // Then: the payment is settled once, by one of them
        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(x => x.StatusCode).Order());
        var payment = Assert.Single(await PaymentsAsync(server, checkout));
        Assert.Equal(PaymentState.Succeeded, payment.State);
        Assert.Single(await HistoryAsync(server, checkout));
        Assert.Equal(expired ? 0 : 1, await QueryDatabaseAsync(server, context =>
            context.Subscriptions.CountAsync(x => x.SellerId == checkout.SellerId, Token)));
    }

    // AF-06 (FR-CK-31).

    [FunctionalFact]
    public async Task GivenACheckoutThatExpiredWaiting_WhenItsPaymentIsConfirmed_ThenItIsRecordedAndOwedBackOutsideMoneta()
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server);
        var pending = await WaitingAsync(server, checkout);
        await ExpireAsync(server);

        // When
        var page = await PageAsync(server, checkout);
        var listed = await ListAsync(server, checkout);
        var confirmed = await ConfirmAsync(server, checkout, pending.PublicId);

        // Then: the payment waited through the expiry, and its confirmation is recorded
        Assert.Equal("Expired", page.GetProperty("state").GetString());
        Assert.Equal(JsonValueKind.Null, page.GetProperty("manualPix").ValueKind);
        var row = Assert.Single((await JsonAsync(listed)).GetProperty("data").GetProperty("payments").EnumerateArray());
        Assert.Equal(("Pending", "Expired"),
            (row.GetProperty("state").GetString(), row.GetProperty("checkoutState").GetString()));
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        var envelope = await JsonAsync(confirmed);
        Assert.Equal([ManualPixPaymentMessages.ConfirmedLate], Messages(envelope));
        var data = envelope.GetProperty("data").GetProperty("payment");
        Assert.Equal(("Succeeded", "Expired", true), (data.GetProperty("state").GetString(),
            data.GetProperty("checkoutState").GetString(), data.GetProperty("returnOutsideMoneta").GetBoolean()));
        var payment = Assert.Single(await PaymentsAsync(server, checkout));
        Assert.Equal((PaymentState.Succeeded, _owner), (payment.State, payment.ConfirmedBy));
        Assert.NotNull(payment.RefundDueAt);

        // Nothing starts, and the app hears of the expiry only
        var stored = await StoredAsync(server, checkout);
        Assert.Equal((CheckoutState.Expired, BillState.Void), (stored.State, stored.Bill!.State));
        Assert.Null(stored.Subscription);
        Assert.Equal([EventTypes.CheckoutExpired], await EventsAsync(server, checkout));
        Assert.True(ReturnOutsideMoneta(Assert.Single(await HistoryAsync(server, checkout)).After!));

        // When: the scheduler looks for the payments it refunds itself (FR-CK-30)
        await using var scope = server.Services.CreateAsyncScope();
        var owed = await scope.ServiceProvider.GetRequiredService<Refunds>().OwedAsync(1000, Token);

        // Then: a manual Pix payment is never among them (FR-RF-14)
        Assert.DoesNotContain(owed, x => x.PublicId == payment.PublicId);
        Assert.Empty(await QueryDatabaseAsync(server, context => context.Refunds.AsNoTracking()
            .Where(x => x.Payment.Bill.SellerId == checkout.SellerId).ToListAsync(Token)));
    }

    [FunctionalFact]
    public async Task GivenACheckoutThatExpiredWaiting_WhenItsPaymentIsRejected_ThenThePaymentFailsAndNothingElseChanges()
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server);
        var pending = await WaitingAsync(server, checkout);
        await ExpireAsync(server);

        // When
        var rejected = await RejectAsync(server, checkout, pending.PublicId);

        // Then
        Assert.Equal(HttpStatusCode.OK, rejected.StatusCode);
        var payment = Assert.Single(await PaymentsAsync(server, checkout));
        Assert.Equal((PaymentState.Failed, _owner, null), (payment.State, payment.ConfirmedBy, payment.RefundDueAt));
        Assert.Equal(CheckoutState.Expired, (await StoredAsync(server, checkout)).State);
        Assert.Equal([EventTypes.CheckoutExpired], await EventsAsync(server, checkout));
    }

    // AF-07 (FR-PL-12).

    [FunctionalFact]
    public async Task GivenASuspendedSeller_WhenTheCustomerChoosesPix_ThenThePaymentIsRefused()
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server);
        await DetailsAsync(server, checkout);
        await SuspendAsync(server, checkout.Seller);

        // When
        var page = await PageAsync(server, checkout);
        var chosen = await ChooseAsync(server, checkout);

        // Then
        Assert.False(page.GetProperty("manualPixOffered").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, chosen.StatusCode);
        Assert.Equal([CheckoutPageMessages.SellerCannotTakePayments], Errors(await JsonAsync(chosen)));
        Assert.Empty(await PaymentsAsync(server, checkout));
    }

    [FunctionalFact]
    public async Task GivenASellerSuspendedWithAPendingPayment_WhenItsOwnerConfirmsOrRejects_ThenItIsForbiddenAndNothingChanges()
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server);
        var pending = await WaitingAsync(server, checkout);
        await SuspendAsync(server, checkout.Seller);

        // When
        var confirmed = await ConfirmAsync(server, checkout, pending.PublicId);
        var rejected = await RejectAsync(server, checkout, pending.PublicId);
        var listed = await ListAsync(server, checkout);

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, confirmed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, rejected.StatusCode);
        Assert.Equal([SellerAccessMessages.Suspended], Errors(await JsonAsync(confirmed)));
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.Single((await JsonAsync(listed)).GetProperty("data").GetProperty("payments").EnumerateArray());
        await AssertStillWaitingAsync(server, checkout);
    }

    // UC-11 AF-03.

    [FunctionalFact]
    public async Task GivenAPendingPayment_WhenManualPixIsTurnedOff_ThenItIsStillShownListedAndConfirmed()
    {
        // Given
        var server = StartServer();
        var checkout = await CheckoutAsync(server);
        var pending = await WaitingAsync(server, checkout);
        var code = (await PageAsync(server, checkout)).GetProperty("manualPix").GetProperty("code").GetString();

        // When
        var off = await SendAsync(server, HttpMethod.Delete, $"/api/sellers/{checkout.Seller.PublicId}/manual-pix",
            person: _owner);
        var page = await PageAsync(server, checkout);
        var listed = await ListAsync(server, checkout);
        var confirmed = await ConfirmAsync(server, checkout, pending.PublicId);

        // Then
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        Assert.Equal(code, page.GetProperty("manualPix").GetProperty("code").GetString());
        Assert.Single((await JsonAsync(listed)).GetProperty("data").GetProperty("payments").EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, confirmed.StatusCode);
        Assert.Equal(CheckoutState.Paid, (await StoredAsync(server, checkout)).State);
    }
}
