using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

/// <summary>UC-40, App API steps 1 and 2: the app creates a customer of its seller (FR-CU-01 to FR-CU-03).</summary>
public class AppCustomerTests
{
    private static readonly DateTimeOffset s_now = new(2027, 3, 1, 12, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _clock = new(s_now);
    private readonly AsyncFakeRepository<Integration, long> _integrations = new();
    private readonly AsyncFakeRepository<Customer, long> _customers = new();
    private readonly Seller _seller = Seller.Create("Alpha", "BR", s_now.AddYears(-1));
    private readonly Integration _integration;

    public AppCustomerTests()
    {
        _integration = Integration.Create(_seller, "App", Guid.NewGuid(), s_now);
        _integrations.CreateAsync(_integration).GetAwaiter().GetResult();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private CreateAppCustomerCommandHandler Handler() => new(new AppAccess(_integrations), _customers,
        new CreateAppCustomerCommandValidator(), _clock);

    private CreateAppCustomerCommand Command(string? email = "Ada@Example.com", string? name = "Ada Lovelace",
        string? country = "br", string? taxNumber = "529.982.247-25", string? reference = "user-42",
        Integration? integration = null) => new()
        {
            IntegrationId = (integration ?? _integration).PublicId,
            Email = email,
            Name = name,
            BillingCountry = country,
            TaxNumber = taxNumber,
            Reference = reference
        };

    [UnitFact]
    public async Task GivenAValidCustomer_WhenTheAppCreatesIt_ThenItIsKeptForTheKeysSeller()
    {
        // When
        var output = await Handler().HandleAsync(Command(), Token);

        // Then
        Assert.Equal([AppCustomerMessages.Created], output.Messages);
        var customer = Assert.Single(_customers.Query());
        Assert.Equal((_seller, "Ada@Example.com", "ada@example.com", "Ada Lovelace", "BR", "52998224725", "user-42",
            s_now), (customer.Seller, customer.Email, customer.NormalizedEmail, customer.Name, customer.BillingCountry,
            customer.TaxNumber, customer.Reference, customer.CreatedAt));
        Assert.Equal((customer.PublicId, "Ada@Example.com", "user-42", (DateTimeOffset?)null),
            (output.Data!.Customer.Id, output.Data.Customer.Email, output.Data.Customer.Reference,
                output.Data.Customer.DeletedAt));
    }

    [UnitFact]
    public async Task GivenAnEmailOfTheSellerInAnotherCase_WhenTheAppCreatesACustomer_ThenItIsRefusedWith409()
    {
        // AF-01
        await Handler().HandleAsync(Command(), Token);

        var output = await Handler().HandleAsync(Command(email: "  ADA@example.COM ", reference: "other"), Token);

        Assert.Equal([AppCustomerMessages.EmailTaken], output.Errors);
        Assert.Equal(409, AppCustomerMessages.StatusCodes[AppCustomerMessages.EmailTaken]);
        Assert.Single(_customers.Query());
    }

    [UnitFact]
    public async Task GivenTheSameEmailAtAnotherSeller_WhenTheAppCreatesACustomer_ThenItIsCreated()
    {
        // FR-CU-01 is per seller.
        var other = Integration.Create(Seller.Create("Beta", "BR", s_now), "App", Guid.NewGuid(), s_now);
        await _integrations.CreateAsync(other, Token);
        await Handler().HandleAsync(Command(), Token);

        var output = await Handler().HandleAsync(Command(integration: other), Token);

        Assert.True(output.Success);
        Assert.Equal(2, _customers.Query().Count());
    }

    [UnitTheory]
    [InlineData("not-an-email", "Ada", "BR", null, null, AppCustomerMessages.EmailInvalid)]
    [InlineData(null, "Ada", "BR", null, null, AppCustomerMessages.EmailInvalid)]
    [InlineData("ada@example.com", " ", "BR", null, null, AppCustomerMessages.NameInvalid)]
    [InlineData("ada@example.com", "Ada", "XX", null, null, AppCustomerMessages.CountryInvalid)]
    [InlineData("ada@example.com", "Ada", "BR", "111.111.111-11", null, AppCustomerMessages.TaxNumberInvalid)]
    public async Task GivenAnInvalidField_WhenTheAppCreatesACustomer_ThenItIsNamedWith400(string? email, string? name,
        string? country, string? taxNumber, string? reference, string error)
    {
        // AF-02
        var output = await Handler().HandleAsync(Command(email, name, country, taxNumber, reference), Token);

        Assert.Equal([error], output.Errors);
        Assert.Equal(400, AppCustomerMessages.StatusCodes[error]);
        Assert.Empty(_customers.Query());
    }

    [UnitFact]
    public async Task GivenAReferenceOver200Characters_WhenTheAppCreatesACustomer_ThenItIsRefusedWith400()
    {
        // AF-02 (FR-CU-02)
        var output = await Handler().HandleAsync(Command(reference: new string('r', 201)), Token);

        Assert.Equal([AppCustomerMessages.ReferenceInvalid], output.Errors);
    }

    [UnitFact]
    public async Task GivenACustomerAbroad_WhenCreatedWithATaxNumber_ThenTheNumberIsKeptAsGiven()
    {
        var output = await Handler().HandleAsync(Command(country: "US", taxNumber: "12-3456789"), Token);

        Assert.True(output.Success);
        Assert.Equal("12-3456789", Assert.Single(_customers.Query()).TaxNumber);
    }

    [UnitFact]
    public async Task GivenARevokedOrUnknownKey_WhenTheAppCreatesACustomer_ThenItIsRefused()
    {
        // AF-05
        var output = await Handler().HandleAsync(
            Command(integration: Integration.Create(_seller, "Gone", Guid.NewGuid(), s_now)), Token);

        Assert.Equal([AppMessages.KeyRefused], output.Errors);
        Assert.Equal(401, AppCustomerMessages.StatusCodes[AppMessages.KeyRefused]);
    }
}
