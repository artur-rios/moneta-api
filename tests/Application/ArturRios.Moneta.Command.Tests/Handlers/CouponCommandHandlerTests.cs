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

public class CouponCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Product, long> _products = new();
    private readonly AsyncFakeRepository<Coupon, long> _coupons = new();
    private readonly Guid _person = Guid.NewGuid();
    private readonly Seller _seller;
    private readonly Product _plan;

    public CouponCommandHandlerTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        _plan = Product.Create(_seller, "Pro", null, ProductKind.Plan, _person, _clock.GetUtcNow());
        _products.CreateAsync(_plan).GetAwaiter().GetResult();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SellerAccess Access() => new(_members, new AsyncFakeRepository<FormerMember, long>());

    private CreateCouponCommandHandler Creator() =>
        new(Access(), _products, _coupons, new CreateCouponCommandValidator(_clock), _clock);

    private ArchiveCouponCommandHandler Archiver() => new(Access(), _coupons, _clock);

    private async Task MemberAsync(MemberRole role = MemberRole.Admin) =>
        await _members.CreateAsync(Member.Create(_seller, _person, "Ada", "ada@example.com", role,
            _clock.GetUtcNow()), Token);

    private CreateCouponCommand Create(string? code = "SAVE10", decimal? percent = 10m, long? amount = null,
        string? currency = null, string? duration = "Once", int? periods = null, DateTimeOffset? expires = null,
        int? maxUses = null, List<Guid>? products = null) => new()
        {
            Code = code,
            PercentOff = percent,
            AmountOff = amount,
            Currency = currency,
            Duration = duration,
            DurationPeriods = periods,
            ExpiresAt = expires,
            MaxUses = maxUses,
            Products = products,
            SellerId = _seller.PublicId,
            ActingIdentityId = _person
        };

    [UnitTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    public async Task GivenAnOwnerOrAdmin_WhenTheyCreateARepeatingAmountCouponForAProduct_ThenItIsSaved(
        MemberRole role)
    {
        // Given
        await MemberAsync(role);

        // When
        var result = await Creator().HandleAsync(Create("Launch-2027", null, 1000, "brl", "repeating", 3,
            _clock.GetUtcNow().AddDays(30), 50, [_plan.PublicId, _plan.PublicId]), Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([CouponMessages.Created], result.Messages);
        var coupon = Assert.Single(_coupons.Query());
        Assert.Equal(("Launch-2027", (long?)1000, "BRL", CouponDuration.Repeating, (int?)3, (int?)50),
            (coupon.Code, coupon.AmountOff, coupon.Currency, coupon.Duration, coupon.DurationPeriods, coupon.MaxUses));
        Assert.Same(_plan, Assert.Single(coupon.Products));
        Assert.Equal(coupon.PublicId, result.Data!.Coupon!.Id);
        Assert.Equal(ChangeRecordKind.Coupon, _seller.Changes.Last().RecordKind);
    }

    [UnitFact]
    public async Task GivenAViewer_WhenTheyCreateOrArchiveACoupon_ThenTheyAreRefused()
    {
        // Given
        await MemberAsync(MemberRole.Viewer);

        // When
        var created = await Creator().HandleAsync(Create(), Token);
        var archived = await Archiver().HandleAsync(new ArchiveCouponCommand
        {
            SellerId = _seller.PublicId,
            CouponId = Guid.NewGuid(),
            ActingIdentityId = _person
        }, Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], created.Errors);
        Assert.Equal([SellerAccessMessages.RoleForbids], archived.Errors);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenAnAdminCreatesACoupon_ThenTheyAreRefused()
    {
        // Given
        _seller.State = SellerState.Suspended;
        await MemberAsync();

        // When
        var result = await Creator().HandleAsync(Create(), Token);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], result.Errors);
    }

    [UnitFact]
    public async Task GivenACodeTakenInAnotherCaseEvenByAnArchivedCoupon_WhenAnAdminCreatesIt_ThenItIsAConflict()
    {
        // Given
        await MemberAsync();
        var old = Coupon.Create(_seller, new CouponTerms("save10", 5m, null, null, CouponDuration.Once, null, null,
            null), [], _person, _clock.GetUtcNow());
        old.Archive(_person, _clock.GetUtcNow());
        await _coupons.CreateAsync(old, Token);
        await _coupons.CreateAsync(Coupon.Create(Seller.Create("Beta", "BR", _clock.GetUtcNow()),
            new CouponTerms("OTHER", 5m, null, null, CouponDuration.Once, null, null, null), [], _person,
            _clock.GetUtcNow()), Token);

        // When
        var taken = await Creator().HandleAsync(Create("SAVE10"), Token);
        var elsewhere = await Creator().HandleAsync(Create("other"), Token);

        // Then
        Assert.Equal([CouponMessages.CodeTaken], taken.Errors);
        Assert.True(elsewhere.Success, string.Join(", ", elsewhere.Errors));
    }

    [UnitTheory]
    [InlineData(null, 10.0, null, null, "Once", null, null, "CodeRequired")]
    [InlineData("no spaces", 10.0, null, null, "Once", null, null, "CodeInvalid")]
    [InlineData("ABCDEFGHIJKLMNOPQRSTUVWXYZABCDEFGHIJKLMNOPQRSTUVWXY", 10.0, null, null, "Once", null, null, "CodeInvalid")]
    [InlineData("X", null, null, null, "Once", null, null, "DiscountRequired")]
    [InlineData("X", 10.0, 500L, "BRL", "Once", null, null, "DiscountRequired")]
    [InlineData("X", 0.0, null, null, "Once", null, null, "PercentInvalid")]
    [InlineData("X", 100.5, null, null, "Once", null, null, "PercentInvalid")]
    [InlineData("X", 10.125, null, null, "Once", null, null, "PercentInvalid")]
    [InlineData("X", null, 0L, "USD", "Once", null, null, "AmountInvalid")]
    [InlineData("X", null, 500L, null, "Once", null, null, "CurrencyInvalid")]
    [InlineData("X", null, 500L, "EUR", "Once", null, null, "CurrencyInvalid")]
    [InlineData("X", 10.0, null, "BRL", "Once", null, null, "CurrencyWithoutAmount")]
    [InlineData("X", 10.0, null, null, "Weekly", null, null, "DurationInvalid")]
    [InlineData("X", 10.0, null, null, "Repeating", null, null, "PeriodsInvalid")]
    [InlineData("X", 10.0, null, null, "Repeating", 0, null, "PeriodsInvalid")]
    [InlineData("X", 10.0, null, null, "Forever", 2, null, "PeriodsWithoutRepeating")]
    [InlineData("X", 10.0, null, null, "Once", null, 0, "MaxUsesInvalid")]
    public async Task GivenAnInvalidTerm_WhenAnAdminCreatesACoupon_ThenItIsRefusedNamingIt(string? code,
        double? percent, long? amount, string? currency, string duration, int? periods, int? maxUses, string expected)
    {
        // Given
        await MemberAsync();
        var message = typeof(CouponMessages).GetField(expected)!.GetValue(null);

        // When
        var result = await Creator().HandleAsync(Create(code, (decimal?)percent, amount, currency, duration, periods,
            null, maxUses), Token);

        // Then
        Assert.Equal([message], result.Errors);
        Assert.Empty(_coupons.Query());
    }

    [UnitFact]
    public async Task GivenAnExpiryNowOrEarlier_WhenAnAdminCreatesACoupon_ThenItIsRefused()
    {
        // Given
        await MemberAsync();

        // When
        var result = await Creator().HandleAsync(Create(expires: _clock.GetUtcNow()), Token);

        // Then
        Assert.Equal([CouponMessages.ExpiryPast], result.Errors);
    }

    [UnitFact]
    public async Task GivenProductsTheSellerDoesNotHave_WhenAnAdminCreatesACoupon_ThenEachIsNamed()
    {
        // Given
        await MemberAsync();
        var unknown = Guid.NewGuid();
        var elsewhere = Product.Create(Seller.Create("Beta", "BR", _clock.GetUtcNow()), "Other", null,
            ProductKind.Plan, _person, _clock.GetUtcNow());
        await _products.CreateAsync(elsewhere, Token);

        // When
        var result = await Creator().HandleAsync(Create(products: [_plan.PublicId, unknown, elsewhere.PublicId]),
            Token);

        // Then
        Assert.Equal([CouponMessages.ProductUnknown(unknown), CouponMessages.ProductUnknown(elsewhere.PublicId)],
            result.Errors);
        Assert.Empty(_coupons.Query());
    }

    [UnitFact]
    public async Task GivenACoupon_WhenAnAdminArchivesItTwice_ThenItIsArchivedOnceAndBothSucceed()
    {
        // Given
        await MemberAsync();
        var coupon = Coupon.Create(_seller, new CouponTerms("SAVE10", 10m, null, null, CouponDuration.Once, null,
            null, null), [], _person, _clock.GetUtcNow());
        await _coupons.CreateAsync(coupon, Token);
        var command = new ArchiveCouponCommand
        {
            SellerId = _seller.PublicId,
            CouponId = coupon.PublicId,
            ActingIdentityId = _person
        };

        // When
        var first = await Archiver().HandleAsync(command, Token);
        _clock.Advance(TimeSpan.FromDays(1));
        var second = await Archiver().HandleAsync(command, Token);

        // Then
        Assert.Equal([CouponMessages.Archived], first.Messages);
        Assert.Equal([CouponMessages.Archived], second.Messages);
        Assert.Equal(_clock.GetUtcNow().AddDays(-1), coupon.ArchivedAt);
        Assert.Equal(coupon.ArchivedAt, second.Data!.Coupon!.ArchivedAt);
    }

    [UnitFact]
    public async Task GivenAnotherSellersCouponAndAnUnknownOne_WhenAnAdminArchivesThem_ThenTheyAreNotFound()
    {
        // Given
        await MemberAsync();
        var elsewhere = Coupon.Create(Seller.Create("Beta", "BR", _clock.GetUtcNow()), new CouponTerms("X", 10m,
            null, null, CouponDuration.Once, null, null, null), [], _person, _clock.GetUtcNow());
        await _coupons.CreateAsync(elsewhere, Token);

        foreach (var id in new[] { Guid.NewGuid(), elsewhere.PublicId })
        {
            // When
            var result = await Archiver().HandleAsync(new ArchiveCouponCommand
            {
                SellerId = _seller.PublicId,
                CouponId = id,
                ActingIdentityId = _person
            }, Token);

            // Then
            Assert.Equal([CouponMessages.NotFound], result.Errors);
        }

        Assert.Null(elsewhere.ArchivedAt);
    }
}
