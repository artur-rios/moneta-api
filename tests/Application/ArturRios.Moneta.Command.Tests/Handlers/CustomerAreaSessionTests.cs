using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Tests.Support;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.RateLimiting;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>
///     UC-37: an app asks for a customer's session link, and the link opens the customer area once. UC-38: a customer
///     asks for one by email.
/// </summary>
public class CustomerAreaSessionTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2027, 3, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly AsyncFakeRepository<SessionLink, long> _links = new();
    private readonly FakeSessions _sessions = new();
    private readonly AsyncFakeRepository<OutgoingEmail, long> _emails = new();
    private readonly RecordingOutbox _outbox = new();
    private readonly RecordingDispatcher _dispatcher = new();
    private readonly FakeLimiter _limiter = new();
    private readonly CustomerSessionLimits _limits = new(TimeSpan.FromMinutes(15), TimeSpan.FromMinutes(30));
    private readonly Seller _seller;
    private readonly Integration _integration;
    private readonly Customer _customer;

    public CustomerAreaSessionTests()
    {
        var person = Guid.NewGuid();
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        _integration = Integration.Create(_seller, "App", person, _clock.GetUtcNow());
        _integrations.CreateAsync(_integration).GetAwaiter().GetResult();
        _customer = Customer.Create(_seller, "ada@example.com", "Ada", "BR", "user-42", _clock.GetUtcNow());
        _customers.CreateAsync(_customer).GetAwaiter().GetResult();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>Opens a session for any link still usable, and records each link it was given.</summary>
    private sealed class FakeSessions : ICustomerSessions
    {
        public List<SessionLink> Opened { get; } = [];

        public bool LoseRace { get; set; }

        public Task<string?> OpenAsync(SessionLink link, DateTimeOffset now, CancellationToken cancellationToken)
        {
            if (LoseRace || !link.OpensAt(now))
            {
                return Task.FromResult<string?>(null);
            }

            link.Use(now);
            Opened.Add(link);

            return Task.FromResult<string?>($"session-{Opened.Count}");
        }
    }

    private sealed class FakeLimiter : ITargetRateLimiter
    {
        public List<(string Scope, string Target)> Acquired { get; } = [];

        public bool Spent { get; set; }

        public TimeSpan Window => TimeSpan.FromMinutes(15);

        public bool TryAcquire(string scope, string target)
        {
            Acquired.Add((scope, target));

            return !Spent;
        }
    }

    private CreateSessionLinkCommandHandler Create() => new(new AppAccess(_integrations), _customers, _links,
        new CreateSessionLinkCommandValidator(), new TestLinks(), _limits, _clock);

    private OpenCustomerSessionCommandHandler Open() => new(_links, _sessions, _clock);

    private CreateSessionLinkCommand Ask(Guid? customerId = null, string? returnUrl = "https://app.example.com/account") =>
        new() { IntegrationId = _integration.PublicId, CustomerId = customerId ?? _customer.PublicId, ReturnUrl = returnUrl };

    private static string TokenOf(Uri url) => url.Segments[^1];

    [UnitFact]
    public async Task GivenACustomerOfTheSeller_WhenAnAppAsksForALink_ThenItGetsALinkThatWorksFor15Minutes()
    {
        // When (steps 2 and 3)
        var output = await Create().HandleAsync(Ask(), Token);

        // Then
        Assert.True(output.Success, string.Join(", ", output.Errors));
        Assert.Equal([CustomerAreaMessages.LinkCreated], output.Messages);
        var view = output.Data!.Link!;
        Assert.Equal(_clock.GetUtcNow().AddMinutes(15), view.ExpiresAt);
        Assert.StartsWith("https://ui.example.com/customer-area/link/", view.Url.ToString());
        var saved = Assert.Single(_links.Query());
        Assert.Equal(InvitationTokens.Hash(TokenOf(view.Url)), saved.TokenHash);
        Assert.Equal((_customer.Id, "https://app.example.com/account"), (saved.CustomerId, saved.ReturnUrl));
    }

    [UnitFact]
    public async Task GivenNoReturnAddress_WhenAnAppAsksForALink_ThenTheLinkHasNone()
    {
        var output = await Create().HandleAsync(Ask(returnUrl: null), Token);

        Assert.True(output.Success, string.Join(", ", output.Errors));
        Assert.Null(Assert.Single(_links.Query()).ReturnUrl);
    }

    [UnitTheory]
    [InlineData("http://app.example.com/account")]
    [InlineData("/account")]
    [InlineData("javascript:alert(1)")]
    public async Task GivenAReturnAddressNotAbsoluteHttps_WhenAnAppAsksForALink_ThenItIsRefused(string returnUrl)
    {
        var output = await Create().HandleAsync(Ask(returnUrl: returnUrl), Token);

        Assert.Equal([CustomerAreaMessages.ReturnUrlInvalid], output.Errors);
        Assert.Empty(_links.Query());
    }

    [UnitFact]
    public async Task GivenAnUnknownKey_WhenAnAppAsksForALink_ThenItIsRefused()
    {
        // AF-01
        var output = await Create().HandleAsync(new CreateSessionLinkCommand
        {
            IntegrationId = Guid.NewGuid(),
            CustomerId = _customer.PublicId
        }, Token);

        Assert.Equal([AppMessages.KeyRefused], output.Errors);
        Assert.Empty(_links.Query());
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenItsAppAsksForALink_ThenItIsRefused()
    {
        // AF-04
        _seller.State = SellerState.Suspended;

        var output = await Create().HandleAsync(Ask(), Token);

        Assert.Equal([AppMessages.SellerSuspended], output.Errors);
        Assert.Empty(_links.Query());
    }

    [UnitFact]
    public async Task GivenACustomerOfAnotherSeller_WhenAnAppAsksForTheirLink_ThenTheyAreUnknown()
    {
        // AF-02 (FR-AU-06)
        var other = Customer.Create(Seller.Create("Beta", "BR", _clock.GetUtcNow()), "bob@example.com", "Bob", "BR",
            null, _clock.GetUtcNow());
        await _customers.CreateAsync(other, Token);

        var output = await Create().HandleAsync(Ask(other.PublicId), Token);

        Assert.Equal([CustomerAreaMessages.CustomerNotFound], output.Errors);
        Assert.Empty(_links.Query());
    }

    [UnitFact]
    public async Task GivenAnUnknownCustomer_WhenAnAppAsksForTheirLink_ThenTheyAreUnknown()
    {
        var output = await Create().HandleAsync(Ask(Guid.NewGuid()), Token);

        Assert.Equal([CustomerAreaMessages.CustomerNotFound], output.Errors);
    }

    private async Task<string> LinkAsync()
    {
        var output = await Create().HandleAsync(Ask(), Token);

        return TokenOf(output.Data!.Link!.Url);
    }

    [UnitFact]
    public async Task GivenALink_WhenItIsOpened_ThenASessionOfItsCustomerStartsWithTheAppsReturnAddress()
    {
        // Given
        var token = await LinkAsync();
        _clock.Advance(TimeSpan.FromMinutes(5));

        // When (step 4)
        var output = await Open().HandleAsync(new OpenCustomerSessionCommand { Token = token }, Token);

        // Then
        Assert.True(output.Success, string.Join(", ", output.Errors));
        Assert.Equal([CustomerAreaMessages.SessionOpened], output.Messages);
        Assert.Equal(new CustomerSessionView("session-1", _customer.PublicId, "Ada", "ada@example.com",
            _seller.PublicId, "Alpha", "https://app.example.com/account"), output.Data!.Session);
        Assert.Equal(_clock.GetUtcNow(), Assert.Single(_sessions.Opened).UsedAt);
    }

    [UnitFact]
    public async Task GivenAUsedLink_WhenItIsOpenedAgain_ThenItIsRefused()
    {
        // AF-03
        var token = await LinkAsync();
        await Open().HandleAsync(new OpenCustomerSessionCommand { Token = token }, Token);

        var output = await Open().HandleAsync(new OpenCustomerSessionCommand { Token = token }, Token);

        Assert.Equal([CustomerAreaMessages.LinkRefused], output.Errors);
        Assert.Single(_sessions.Opened);
    }

    [UnitFact]
    public async Task GivenALinkOlderThan15Minutes_WhenItIsOpened_ThenItIsRefused()
    {
        // AF-03
        var token = await LinkAsync();
        _clock.Advance(TimeSpan.FromMinutes(15));

        var output = await Open().HandleAsync(new OpenCustomerSessionCommand { Token = token }, Token);

        Assert.Equal([CustomerAreaMessages.LinkRefused], output.Errors);
        Assert.Empty(_sessions.Opened);
    }

    [UnitFact]
    public async Task GivenALinkAnotherRequestUsedMeanwhile_WhenItIsOpened_ThenItIsRefused()
    {
        var token = await LinkAsync();
        _sessions.LoseRace = true;

        var output = await Open().HandleAsync(new OpenCustomerSessionCommand { Token = token }, Token);

        Assert.Equal([CustomerAreaMessages.LinkRefused], output.Errors);
    }

    [UnitTheory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not a token!")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task GivenATokenNoLinkHas_WhenItIsOpened_ThenItIsRefusedTheSameWay(string? token)
    {
        await LinkAsync();

        var output = await Open().HandleAsync(new OpenCustomerSessionCommand { Token = token }, Token);

        Assert.Equal([CustomerAreaMessages.LinkRefused], output.Errors);
        Assert.Empty(_sessions.Opened);
    }

    // UC-38.

    private RequestSessionLinkCommandHandler Request() => new(_customers, _links, _emails, _outbox, _dispatcher,
        new RequestSessionLinkCommandValidator(), _limiter, new TestLinks(), _limits, new TestTransactions(), _clock);

    private RequestSessionLinkCommand Requested(string email = "ada@example.com", Guid? sellerId = null) =>
        new() { Email = email, SellerId = sellerId ?? _seller.PublicId };

    [UnitFact]
    public async Task GivenACustomersEmail_WhenTheyAskForALink_ThenItIsEmailedInTheirLanguageInTheSellersName()
    {
        // When (steps 1 to 3)
        var output = await Request().HandleAsync(Requested(" ADA@Example.com "), Token);

        // Then
        Assert.True(output.Success, string.Join(", ", output.Errors));
        Assert.Equal([CustomerAreaMessages.LinkRequested], output.Messages);
        var link = Assert.Single(_links.Query());
        Assert.Equal((_customer.Id, (string?)null, _clock.GetUtcNow().AddMinutes(15)),
            (link.CustomerId, link.ReturnUrl, link.ExpiresAt));
        var email = Assert.Single(_outbox.Queued);
        Assert.Equal(("ada@example.com", "Alpha: seu link de acesso"), (email.To, email.Subject));
        var url = email.Body.Split('\n').Select(x => x.Trim()).Single(x => x.StartsWith("https://"));
        Assert.Equal(link.TokenHash, InvitationTokens.Hash(new Uri(url).Segments[^1]));
        Assert.EndsWith($"?seller={_seller.PublicId}", url);
        Assert.Contains("15 minutos", email.Body);
        Assert.Single(_emails.Query());
        // Hermes is not called before the answer, so a customer's answer takes no longer than a stranger's (AF-01).
        Assert.Empty(_outbox.Tried);
        Assert.Same(Assert.Single(_emails.Query()), Assert.Single(_dispatcher.Dispatched));
        Assert.Equal([("customer-link", " ADA@Example.com ")], _limiter.Acquired);
    }

    [UnitFact]
    public async Task GivenACustomerOutsideBrazil_WhenTheyAskForALink_ThenItIsInEnglish()
    {
        var bob = Customer.Create(_seller, "bob@example.com", "Bob", "US", null, _clock.GetUtcNow());
        await _customers.CreateAsync(bob, Token);

        await Request().HandleAsync(Requested("bob@example.com"), Token);

        var email = Assert.Single(_outbox.Queued);
        Assert.Equal("Alpha: your sign-in link", email.Subject);
        Assert.Contains("Hello Bob", email.Body);
        Assert.Contains("15 minutes", email.Body);
    }

    [UnitFact]
    public async Task GivenAnEmailUnknownToTheSeller_WhenAskedFor_ThenTheAnswerIsTheSameAndNothingIsSent()
    {
        // AF-01 (FR-CA-02)
        var known = await Request().HandleAsync(Requested(), Token);
        _outbox.Queued.Clear();

        var unknown = await Request().HandleAsync(Requested("nobody@example.com"), Token);

        Assert.Equal(known.Success, unknown.Success);
        Assert.Equal(known.Messages, unknown.Messages);
        Assert.Equal(known.Errors, unknown.Errors);
        Assert.Empty(_outbox.Queued);
        Assert.Single(_links.Query());
    }

    [UnitFact]
    public async Task GivenAnotherSellersCustomerOrAnUnknownSeller_WhenAskedFor_ThenTheAnswerIsTheSameAndNothingIsSent()
    {
        var beta = Seller.Create("Beta", "BR", _clock.GetUtcNow());
        var bob = Customer.Create(beta, "bob@example.com", "Bob", "BR", null, _clock.GetUtcNow());
        await _customers.CreateAsync(bob, Token);

        var otherSeller = await Request().HandleAsync(Requested("bob@example.com"), Token);
        var unknownSeller = await Request().HandleAsync(Requested(sellerId: Guid.NewGuid()), Token);

        Assert.Equal([CustomerAreaMessages.LinkRequested], otherSeller.Messages);
        Assert.Equal([CustomerAreaMessages.LinkRequested], unknownSeller.Messages);
        Assert.Empty(_outbox.Queued);
        Assert.Empty(_links.Query());
        Assert.Empty(_dispatcher.Dispatched);
    }

    [UnitTheory]
    [InlineData("")]
    [InlineData("ada")]
    [InlineData("Ada <ada@example.com>")]
    public async Task GivenAnInvalidAddress_WhenAskedFor_ThenAValidOneIsAskedFor(string email)
    {
        // AF-03
        var output = await Request().HandleAsync(Requested(email), Token);

        Assert.Equal([CustomerAreaMessages.EmailInvalid], output.Errors);
        Assert.Empty(_outbox.Queued);
    }

    [UnitFact]
    public async Task GivenAnEmailAskedForTooOften_WhenAskedAgain_ThenItIsRefusedWhetherKnownOrNot()
    {
        // NFR-11
        _limiter.Spent = true;

        var known = await Request().HandleAsync(Requested(), Token);
        var unknown = await Request().HandleAsync(Requested("nobody@example.com"), Token);

        Assert.Equal([CustomerAreaMessages.TooManyRequests], known.Errors);
        Assert.Equal([CustomerAreaMessages.TooManyRequests], unknown.Errors);
        Assert.Empty(_outbox.Queued);
    }

    [UnitFact]
    public async Task GivenAnEmailedLink_WhenItIsOpened_ThenTheCustomersSessionStartsWithoutAReturnAddress()
    {
        // Steps 4 and 5
        await Request().HandleAsync(Requested(), Token);
        var url = Assert.Single(_outbox.Queued).Body.Split('\n').Select(x => x.Trim())
            .Single(x => x.StartsWith("https://"));

        var output = await Open().HandleAsync(new OpenCustomerSessionCommand { Token = new Uri(url).Segments[^1] },
            Token);

        Assert.True(output.Success, string.Join(", ", output.Errors));
        Assert.Null(output.Data!.Session!.ReturnUrl);
    }
}
