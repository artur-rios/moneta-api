using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class UpdateSellerSettingsCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Seller, long> _sellers = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;

    public UpdateSellerSettingsCommandHandlerTests() =>
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private UpdateSellerSettingsCommandHandler Handler() =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _sellers,
            new UpdateSellerSettingsCommandValidator(), _clock);

    private async Task MemberAsync(MemberRole role)
    {
        await _sellers.CreateAsync(_seller, Token);
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role,
            _clock.GetUtcNow()), Token);
    }

    private UpdateSellerSettingsCommand Command(string? name = "Beta", string? country = "BR",
        string? taxNumber = "529.982.247-25", int? suspensionDays = 45, int? retentionYears = 7,
        bool? customerCouponCodes = true) => new()
        {
            Name = name,
            Country = country,
            TaxNumber = taxNumber,
            SuspensionDays = suspensionDays,
            RetentionYears = retentionYears,
            CustomerCouponCodes = customerCouponCodes,
            SellerId = _seller.PublicId,
            ActingIdentityId = _person
        };

    [UnitTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    public async Task GivenAnOwnerOrAdmin_WhenTheySaveTheSettings_ThenTheyAreSavedAndRecorded(MemberRole role)
    {
        // Given
        await MemberAsync(role);

        // When
        var result = await Handler().HandleAsync(Command(), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([SellerSettingsMessages.Saved], result.Messages);
        Assert.Equal("Beta", _seller.Name);
        Assert.Equal("52998224725", _seller.TaxNumber);
        Assert.Equal(45, _seller.SuspensionDays);
        Assert.Equal(7, _seller.RetentionYears);
        Assert.True(_seller.CustomerCouponCodes);
        Assert.Equal("52998224725", result.Data!.TaxNumber);
        Assert.Equal(_person, Assert.Single(_seller.Changes).Actor);
    }

    [UnitFact]
    public async Task GivenAnotherCountry_WhenItsTaxNumberIsAnything_ThenItIsTaken()
    {
        // Given
        await MemberAsync(MemberRole.Owner);

        // When
        var result = await Handler().HandleAsync(Command(country: "us", taxNumber: " 12-3456789 "), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal("US", _seller.Country);
        Assert.Equal("12-3456789", _seller.TaxNumber);
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheySaveTheSettings_ThenTheirRoleForbidsIt()
    {
        // Given
        await MemberAsync(MemberRole.Viewer);

        // When
        var result = await Handler().HandleAsync(Command(), Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], result.Errors);
        Assert.Equal("Alpha", _seller.Name);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenItsOwnerSavesTheSettings_ThenItIsReadOnly()
    {
        // Given
        await MemberAsync(MemberRole.Owner);
        _seller.State = SellerState.Suspended;

        // When
        var result = await Handler().HandleAsync(Command(), Token);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], result.Errors);
    }

    [UnitTheory]
    [InlineData(null, "BR", "52998224725", 30, 5, SellerSettingsMessages.NameRequired)]
    [InlineData("101", "BR", "52998224725", 30, 5, SellerSettingsMessages.NameTooLong)]
    [InlineData("Beta", null, "52998224725", 30, 5, SellerSettingsMessages.CountryRequired)]
    [InlineData("Beta", "XX", "52998224725", 30, 5, SellerSettingsMessages.CountryUnknown)]
    [InlineData("Beta", "BR", "52998224724", 30, 5, SellerSettingsMessages.TaxNumberInvalid)]
    [InlineData("Beta", "US", "33", 30, 5, SellerSettingsMessages.TaxNumberTooLong)]
    [InlineData("Beta", "BR", null, 0, 5, SellerSettingsMessages.SuspensionDaysOutOfRange)]
    [InlineData("Beta", "BR", null, 91, 5, SellerSettingsMessages.SuspensionDaysOutOfRange)]
    [InlineData("Beta", "BR", null, null, 5, SellerSettingsMessages.SuspensionDaysRequired)]
    [InlineData("Beta", "BR", null, 30, 4, SellerSettingsMessages.RetentionYearsTooShort)]
    [InlineData("Beta", "BR", null, 30, 101, SellerSettingsMessages.RetentionYearsTooLong)]
    [InlineData("Beta", "BR", null, 30, null, SellerSettingsMessages.RetentionYearsRequired)]
    public async Task GivenAnInvalidField_WhenSaved_ThenItSaysWhichAndNothingChanges(string? name, string? country,
        string? taxNumber, int? suspensionDays, int? retentionYears, string error)
    {
        // Given
        await MemberAsync(MemberRole.Owner);
        name = name == "101" ? new string('n', 101) : name;
        taxNumber = taxNumber == "33" ? new string('9', 33) : taxNumber;

        // When
        var result = await Handler().HandleAsync(
            Command(name, country, taxNumber, suspensionDays, retentionYears), Token);

        // Then
        Assert.Equal([error], result.Errors);
        Assert.Equal("Alpha", _seller.Name);
        Assert.Empty(_seller.Changes);
    }

    [UnitFact]
    public async Task GivenNoChoiceAboutCouponCodes_WhenSaved_ThenItIsRequired()
    {
        // Given
        await MemberAsync(MemberRole.Owner);

        // When
        var result = await Handler().HandleAsync(Command(customerCouponCodes: null), Token);

        // Then
        Assert.Equal([SellerSettingsMessages.CustomerCouponCodesRequired], result.Errors);
    }

    [UnitTheory]
    [InlineData(1, 5)]
    [InlineData(90, 100)]
    public async Task GivenTheLimits_WhenSaved_ThenTheyAreTaken(int suspensionDays, int retentionYears)
    {
        // Given
        await MemberAsync(MemberRole.Owner);

        // When
        var result = await Handler().HandleAsync(Command(suspensionDays: suspensionDays,
            retentionYears: retentionYears), Token);

        // Then
        Assert.True(result.Success);
    }

    [UnitTheory]
    [InlineData(null)]
    [InlineData("  ")]
    public async Task GivenInvoicesOn_WhenTheTaxNumberIsCleared_ThenItIsRefusedUntilInvoicesAreOff(string? taxNumber)
    {
        // Given
        await MemberAsync(MemberRole.Owner);
        _seller.TaxNumber = "52998224725";
        _seller.InvoicesOn = true;

        // When
        var result = await Handler().HandleAsync(Command(taxNumber: taxNumber), Token);

        // Then
        Assert.Equal([SellerSettingsMessages.TaxNumberNeededForInvoices], result.Errors);
        Assert.Equal("52998224725", _seller.TaxNumber);
    }
}
