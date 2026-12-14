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
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>UC-37: an app asks for a customer's session link, and the link opens the customer area once.</summary>
public class CustomerAreaSessionTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2027, 3, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly AsyncFakeRepository<SessionLink, long> _links = new();
    private readonly FakeSessions _sessions = new();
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
}
