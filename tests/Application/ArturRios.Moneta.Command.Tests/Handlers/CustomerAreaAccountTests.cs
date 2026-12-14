using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>UC-39 steps 3 and 5: a customer corrects their billing details, and signs out.</summary>
public class CustomerAreaAccountTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2027, 3, 10, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly AsyncFakeRepository<CustomerSession, long> _sessions = new();
    private readonly Seller _seller;
    private readonly Customer _ada;

    public CustomerAreaAccountTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddYears(-1));
        _ada = Customer.Create(_seller, "ada@example.com", "Ada", "US", null, _clock.GetUtcNow());
        _customers.CreateAsync(_ada, CancellationToken.None).GetAwaiter().GetResult();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private UpdateCustomerDetailsCommandHandler Update() =>
        new(_customers, new UpdateCustomerDetailsCommandValidator());

    private UpdateCustomerDetailsCommand Details(string? name = "Ada Lovelace", string? country = "BR",
        string? taxNumber = "529.982.247-25", Guid? customerId = null) =>
        new() { Name = name, BillingCountry = country, TaxNumber = taxNumber, CustomerId = customerId ?? _ada.PublicId };

    [UnitFact]
    public async Task GivenNewDetails_WhenTheCustomerSavesThem_ThenTheyAreKept()
    {
        // When (step 3, FR-CA-06)
        var output = await Update().HandleAsync(Details(), Token);

        // Then
        Assert.True(output.Success, string.Join(", ", output.Errors));
        Assert.Equal([CustomerAreaMessages.DetailsSaved], output.Messages);
        Assert.Equal(("Ada Lovelace", "BR", "52998224725"), (_ada.Name, _ada.BillingCountry, _ada.TaxNumber));
        Assert.Equal(("Ada Lovelace", "ada@example.com", "BR", "52998224725"),
            (output.Data!.Details!.Name, output.Data.Details.Email, output.Data.Details.BillingCountry,
                output.Data.Details.TaxNumber));
    }

    [UnitFact]
    public async Task GivenASubscriptionInDollars_WhenTheCustomerMovesToBrazil_ThenItKeepsItsCurrency()
    {
        // AF-04
        var product = Product.Create(_seller, "Pro", null, ProductKind.Plan, Guid.NewGuid(), _clock.GetUtcNow());
        var price = Price.Create(product, new PriceTerms(4990, 990, PriceInterval.Monthly, null, false),
            Guid.NewGuid(), _clock.GetUtcNow());
        var checkout = Checkout.Open(Integration.Create(_seller, "App", Guid.NewGuid(), _clock.GetUtcNow()),
            new CheckoutTerms(price, 1, null, null, "ada@example.com", null, new Dictionary<string, string>(),
                "https://app.example.com/ok", "https://app.example.com/back", _clock.GetUtcNow().AddHours(1)),
            _clock.GetUtcNow());
        checkout.SetCustomerDetails("ada@example.com", "Ada", "US", null);
        var subscription = Subscription.Start(checkout, _ada, null, trial: false, _clock.GetUtcNow());

        await Update().HandleAsync(Details(), Token);

        Assert.Equal("BR", _ada.BillingCountry);
        Assert.Equal("USD", subscription.Currency);
    }

    [UnitTheory]
    [InlineData("", "BR", null, CustomerAreaMessages.NameInvalid)]
    [InlineData("Ada", "XX", null, CustomerAreaMessages.CountryInvalid)]
    [InlineData("Ada", "", null, CustomerAreaMessages.CountryInvalid)]
    [InlineData("Ada", "BR", "111.111.111-11", CustomerAreaMessages.TaxNumberInvalid)]
    public async Task GivenAnInvalidField_WhenSaved_ThenItIsNamedAndNothingChanges(string name, string country,
        string? taxNumber, string error)
    {
        // AF-02
        var output = await Update().HandleAsync(Details(name, country, taxNumber), Token);

        Assert.Equal([error], output.Errors);
        Assert.Equal(("Ada", "US"), (_ada.Name, _ada.BillingCountry));
    }

    [UnitFact]
    public async Task GivenASellerWithInvoicesOn_WhenACustomerInBrazilClearsTheirTaxNumber_ThenItIsRequired()
    {
        _seller.InvoicesOn = true;

        var output = await Update().HandleAsync(Details(taxNumber: null), Token);

        Assert.Equal([CustomerAreaMessages.TaxNumberRequired], output.Errors);
    }

    [UnitFact]
    public async Task GivenACustomerOutsideBrazil_WhenTheyGiveAnyTaxNumber_ThenItIsKeptAsTyped()
    {
        var output = await Update().HandleAsync(Details(country: "US", taxNumber: " 12-3456789 "), Token);

        Assert.True(output.Success, string.Join(", ", output.Errors));
        Assert.Equal("12-3456789", _ada.TaxNumber);
    }

    [UnitFact]
    public async Task GivenACustomerDeletedMeanwhile_WhenTheySave_ThenTheyAreNotFound()
    {
        var output = await Update().HandleAsync(Details(customerId: Guid.NewGuid()), Token);

        Assert.Equal([CustomerAreaMessages.CustomerNotFound], output.Errors);
    }

    [UnitFact]
    public async Task GivenAnOpenSession_WhenTheCustomerSignsOut_ThenItEnds()
    {
        // Step 5 (FR-CA-08, FR-AU-11)
        var session = CustomerSession.Open(_ada, Guid.NewGuid(), [1, 2, 3], _clock.GetUtcNow().AddMinutes(-5));
        await _sessions.CreateAsync(session, Token);

        var output = await new EndCustomerSessionCommandHandler(_sessions, _clock)
            .HandleAsync(new EndCustomerSessionCommand { SessionId = session.PublicId }, Token);

        Assert.Equal([CustomerAreaMessages.SignedOut], output.Messages);
        Assert.Equal(_clock.GetUtcNow(), session.EndedAt);
        Assert.False(session.IsOpenAt(_clock.GetUtcNow(), TimeSpan.FromMinutes(30)));
    }

    [UnitFact]
    public async Task GivenASessionAlreadyEnded_WhenTheCustomerSignsOutAgain_ThenItStaysEndedWhenItWas()
    {
        var session = CustomerSession.Open(_ada, Guid.NewGuid(), [1, 2, 3], _clock.GetUtcNow().AddMinutes(-5));
        session.End(_clock.GetUtcNow().AddMinutes(-1));
        await _sessions.CreateAsync(session, Token);

        var output = await new EndCustomerSessionCommandHandler(_sessions, _clock)
            .HandleAsync(new EndCustomerSessionCommand { SessionId = session.PublicId }, Token);

        Assert.Equal([CustomerAreaMessages.SignedOut], output.Messages);
        Assert.Equal(_clock.GetUtcNow().AddMinutes(-1), session.EndedAt);
    }
}
