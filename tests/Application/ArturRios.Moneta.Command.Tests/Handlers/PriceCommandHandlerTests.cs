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

public class PriceCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Product, long> _products = new();
    private readonly AsyncFakeRepository<Price, long> _prices = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly Product _plan;
    private readonly Product _book;

    public PriceCommandHandlerTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        _plan = Product.Create(_seller, "Pro", null, ProductKind.Plan, _person, _clock.GetUtcNow());
        _book = Product.Create(_seller, "Book", null, ProductKind.OneOff, _person, _clock.GetUtcNow());
        _products.CreateAsync(_plan).GetAwaiter().GetResult();
        _products.CreateAsync(_book).GetAwaiter().GetResult();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SellerAccess Access() => new(_members, new AsyncFakeRepository<FormerMember, long>());

    private CreatePriceCommandHandler Creator() =>
        new(Access(), _products, _prices, new CreatePriceCommandValidator(), _clock);

    private UpdatePriceCommandHandler Updater() =>
        new(Access(), _prices, new UpdatePriceCommandValidator(), _clock);

    private ArchivePriceCommandHandler Archiver() => new(Access(), _prices, _clock);

    private async Task MemberAsync(MemberRole role = MemberRole.Admin) =>
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role,
            _clock.GetUtcNow()), Token);

    private CreatePriceCommand Create(Product product, long? brl = 4990, long? usd = null, string? interval = "Monthly",
        int? trial = null, bool? perSeat = null) => new()
        {
            AmountBrl = brl,
            AmountUsd = usd,
            Interval = interval,
            TrialDays = trial,
            PerSeat = perSeat,
            SellerId = _seller.PublicId,
            ProductId = product.PublicId,
            ActingIdentityId = _person
        };

    private UpdatePriceCommand Update(Price price, long? brl = 5990, string? interval = "Monthly") => new()
    {
        AmountBrl = brl,
        Interval = interval,
        SellerId = _seller.PublicId,
        PriceId = price.PublicId,
        ActingIdentityId = _person
    };

    private async Task<Price> PriceAsync(Product? product = null)
    {
        var price = Price.Create(product ?? _plan, new PriceTerms(4990, null, PriceInterval.Monthly, null, false),
            _person, _clock.GetUtcNow());
        await _prices.CreateAsync(price, Token);

        return price;
    }

    [UnitTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    public async Task GivenAnOwnerOrAdmin_WhenTheyPriceAPlanInBothCurrenciesWithATrialPerSeat_ThenItIsSaved(
        MemberRole role)
    {
        // Given
        await MemberAsync(role);

        // When
        var result = await Creator().HandleAsync(Create(_plan, 4990, 999, "yearly", 14, true), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([PriceMessages.Created], result.Messages);
        var price = Assert.Single(_prices.Query());
        Assert.Equal(new PriceTerms(4990, 999, PriceInterval.Yearly, 14, true), price.Terms);
        Assert.Equal((price.PublicId, _plan.PublicId), (result.Data!.Id, result.Data.ProductId));
        Assert.Equal(ChangeRecordKind.Price, _seller.Changes.Last().RecordKind);
    }

    [UnitFact]
    public async Task GivenAOneOffProduct_WhenAnAdminPricesItInUsdOnly_ThenItIsSavedWithoutPlanTerms()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Creator().HandleAsync(Create(_book, null, 1500, null), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal(new PriceTerms(null, 1500, null, null, false), Assert.Single(_prices.Query()).Terms);
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyCreateChangeOrArchiveAPrice_ThenTheyAreRefused()
    {
        // Given
        await MemberAsync(MemberRole.Viewer);
        var price = await PriceAsync();

        // When
        var created = await Creator().HandleAsync(Create(_plan), Token);
        var updated = await Updater().HandleAsync(Update(price), Token);
        var archived = await Archiver().HandleAsync(new ArchivePriceCommand
        {
            SellerId = _seller.PublicId,
            PriceId = price.PublicId,
            ActingIdentityId = _person
        }, Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], created.Errors);
        Assert.Equal([SellerAccessMessages.RoleForbids], updated.Errors);
        Assert.Equal([SellerAccessMessages.RoleForbids], archived.Errors);
        Assert.Equal((4990L, (DateTimeOffset?)null), (price.AmountBrl!.Value, price.ArchivedAt));
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenAnAdminCreatesAPrice_ThenTheyAreRefused()
    {
        // Given
        _seller.State = SellerState.Suspended;
        await MemberAsync();

        // When
        var result = await Creator().HandleAsync(Create(_plan), Token);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], result.Errors);
    }

    [UnitTheory]
    [InlineData(null, null, "Monthly", null, PriceMessages.AmountRequired)]
    [InlineData(0L, null, "Monthly", null, PriceMessages.AmountNotPositive)]
    [InlineData(4990L, -1L, "Monthly", null, PriceMessages.AmountNotPositive)]
    [InlineData(4990L, null, "Weekly", null, PriceMessages.IntervalInvalid)]
    [InlineData(4990L, null, "Monthly", 0, "trial")]
    [InlineData(4990L, null, "Monthly", 366, "trial")]
    public async Task GivenAnInvalidAmountIntervalOrTrial_WhenAnAdminCreatesAPrice_ThenItIsRefused(long? brl,
        long? usd, string interval, int? trial, string expected)
    {
        // Given
        await MemberAsync();

        // When
        var result = await Creator().HandleAsync(Create(_plan, brl, usd, interval, trial), Token);

        // Then
        Assert.Equal([expected == "trial" ? PriceMessages.TrialOutOfRange : expected], result.Errors);
        Assert.Empty(_prices.Query());
    }

    [UnitTheory]
    [InlineData(true, null, null, null, PriceMessages.PlanNeedsInterval)]
    [InlineData(false, "Monthly", null, null, PriceMessages.OneOffHasPlanTerms)]
    [InlineData(false, null, 7, null, PriceMessages.OneOffHasPlanTerms)]
    [InlineData(false, null, null, true, PriceMessages.OneOffHasPlanTerms)]
    public async Task GivenTermsThatDoNotFitTheProductsKind_WhenAnAdminCreatesAPrice_ThenItIsRefused(bool plan,
        string? interval, int? trial, bool? perSeat, string expected)
    {
        // Given
        await MemberAsync();

        // When
        var result = await Creator().HandleAsync(Create(plan ? _plan : _book, 4990, null, interval, trial, perSeat),
            Token);

        // Then
        Assert.Equal([expected], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnArchivedOrUnknownProduct_WhenAnAdminPricesIt_ThenItIsRefused()
    {
        // Given
        await MemberAsync();
        _plan.Archive(_person, _clock.GetUtcNow());
        var elsewhere = Product.Create(Seller.Create("Beta", "BR", _clock.GetUtcNow()), "Other", null,
            ProductKind.Plan, _person, _clock.GetUtcNow());
        await _products.CreateAsync(elsewhere, Token);

        // When
        var archived = await Creator().HandleAsync(Create(_plan), Token);
        var foreign = await Creator().HandleAsync(Create(elsewhere), Token);

        // Then
        Assert.Equal([PriceMessages.ProductArchived], archived.Errors);
        Assert.Equal([ProductMessages.NotFound], foreign.Errors);
        Assert.Empty(_prices.Query());
    }

    [UnitFact]
    public async Task GivenAnUnusedPrice_WhenAnAdminChangesItsTerms_ThenTheyAreSaved()
    {
        // Given
        await MemberAsync();
        var price = await PriceAsync();

        // When
        var result = await Updater().HandleAsync(Update(price, 5990, "Yearly"), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([PriceMessages.Saved], result.Messages);
        Assert.Equal(new PriceTerms(5990, null, PriceInterval.Yearly, null, false), price.Terms);
    }

    [UnitFact]
    public async Task GivenAOneOffPrice_WhenAnAdminGivesItAnInterval_ThenItIsRefused()
    {
        // Given
        await MemberAsync();
        var price = Price.Create(_book, new PriceTerms(1500, null, null, null, false), _person, _clock.GetUtcNow());
        await _prices.CreateAsync(price, Token);

        // When
        var result = await Updater().HandleAsync(Update(price, 1500, "Monthly"), Token);

        // Then
        Assert.Equal([PriceMessages.OneOffHasPlanTerms], result.Errors);
        Assert.Null(price.Interval);
    }

    [UnitFact]
    public async Task GivenAPriceACheckoutUsed_WhenAnAdminChangesItOrSavesItUnchanged_ThenOnlyTheChangeIsRefused()
    {
        // Given
        await MemberAsync();
        var price = await PriceAsync();
        price.MarkUsed(_clock.GetUtcNow());

        // When
        var changed = await Updater().HandleAsync(Update(price, 5990), Token);
        var same = await Updater().HandleAsync(Update(price, 4990), Token);

        // Then
        Assert.Equal([PriceMessages.Used], changed.Errors);
        Assert.Equal([PriceMessages.Saved], same.Messages);
        Assert.Equal(4990, price.AmountBrl);
    }

    [UnitFact]
    public async Task GivenAnotherSellersPriceAndAnUnknownOne_WhenAnAdminChangesOrArchivesThem_ThenTheyAreNotFound()
    {
        // Given
        await MemberAsync();
        var elsewhere = await PriceAsync(Product.Create(Seller.Create("Beta", "BR", _clock.GetUtcNow()), "Other",
            null, ProductKind.Plan, _person, _clock.GetUtcNow()));

        foreach (var id in new[] { Guid.NewGuid(), elsewhere.PublicId })
        {
            // When
            var updated = await Updater().HandleAsync(new UpdatePriceCommand
            {
                AmountBrl = 1,
                Interval = "Monthly",
                SellerId = _seller.PublicId,
                PriceId = id,
                ActingIdentityId = _person
            }, Token);
            var archived = await Archiver().HandleAsync(new ArchivePriceCommand
            {
                SellerId = _seller.PublicId,
                PriceId = id,
                ActingIdentityId = _person
            }, Token);

            // Then
            Assert.Equal([PriceMessages.NotFound], updated.Errors);
            Assert.Equal([PriceMessages.NotFound], archived.Errors);
        }

        Assert.Equal(4990, elsewhere.AmountBrl);
    }

    [UnitFact]
    public async Task GivenAUsedPrice_WhenAnAdminArchivesItTwice_ThenItIsArchivedOnceAndBothSucceed()
    {
        // Given
        await MemberAsync();
        var price = await PriceAsync();
        price.MarkUsed(_clock.GetUtcNow());
        var command = new ArchivePriceCommand
        {
            SellerId = _seller.PublicId,
            PriceId = price.PublicId,
            ActingIdentityId = _person
        };

        // When
        var first = await Archiver().HandleAsync(command, Token);
        _clock.Advance(TimeSpan.FromDays(1));
        var second = await Archiver().HandleAsync(command, Token);

        // Then
        Assert.Equal([PriceMessages.Archived], first.Messages);
        Assert.Equal([PriceMessages.Archived], second.Messages);
        Assert.Equal(_clock.GetUtcNow().AddDays(-1), price.ArchivedAt);
        Assert.Equal(price.ArchivedAt, second.Data!.ArchivedAt);
    }
}
