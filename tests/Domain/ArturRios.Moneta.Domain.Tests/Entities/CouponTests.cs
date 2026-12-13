using System.Text.Json;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class CouponTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_admin = Guid.NewGuid();
    private readonly Seller _seller = Seller.Create("Shop", "BR", s_now);

    private Coupon Create(params Product[] products) => Coupon.Create(_seller,
        new CouponTerms(" Black-Friday_25 ", 25.5m, null, null, CouponDuration.Repeating, 3, s_now.AddDays(10), 100),
        products, s_admin, s_now);

    [UnitFact]
    public void GivenTerms_WhenACouponIsCreated_ThenItKeepsThemUnusedAndIsRecorded()
    {
        // Given
        var plan = Product.Create(_seller, "Pro", null, ProductKind.Plan, s_admin, s_now);

        // When
        var coupon = Create(plan);

        // Then
        Assert.Equal(("Black-Friday_25", "BLACK-FRIDAY_25"), (coupon.Code, coupon.NormalizedCode));
        Assert.Equal((25.5m, (long?)null, CouponDuration.Repeating, (int?)3, (int?)100),
            (coupon.PercentOff!.Value, coupon.AmountOff, coupon.Duration, coupon.DurationPeriods, coupon.MaxUses));
        Assert.Equal(0, coupon.Uses);
        Assert.Same(plan, Assert.Single(coupon.Products));
        var entry = _seller.Changes.Last();
        Assert.Equal((ChangeRecordKind.Coupon, coupon.PublicId, s_admin), (entry.RecordKind, entry.RecordId, entry.Actor));
        Assert.Null(entry.Before);
        var after = JsonDocument.Parse(entry.After!).RootElement;
        Assert.Equal(("Black-Friday_25", "Repeating"), (after.GetProperty("code").GetString(),
            after.GetProperty("duration").GetString()));
        Assert.Equal([plan.PublicId], after.GetProperty("products").EnumerateArray().Select(x => x.GetGuid()));
    }

    [UnitFact]
    public void GivenACoupon_WhenItIsArchivedTwice_ThenItIsArchivedAndRecordedOnce()
    {
        // Given
        var coupon = Create();
        var changes = _seller.Changes.Count;

        // When
        var first = coupon.Archive(s_admin, s_now);
        var second = coupon.Archive(s_admin, s_now.AddDays(1));

        // Then
        Assert.Equal((true, false), (first, second));
        Assert.Equal(s_now, coupon.ArchivedAt);
        Assert.Equal(changes + 1, _seller.Changes.Count);
        Assert.NotNull(_seller.Changes.Last().Before);
    }

    [UnitTheory]
    [InlineData("save10", "SAVE10")]
    [InlineData("Save10", "SAVE10")]
    public void GivenACode_WhenItIsNormalized_ThenCaseIsIgnored(string code, string expected) =>
        Assert.Equal(expected, Coupon.Normalize(code));
}
