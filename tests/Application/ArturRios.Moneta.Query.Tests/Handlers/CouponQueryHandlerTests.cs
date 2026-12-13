using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class CouponQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Coupon, long> _coupons = new();
    private readonly Guid _person = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ListCouponsQueryHandler Handler() =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _coupons);

    private static Coupon Coupon(Seller seller, string code, params Product[] products) => Domain.Entities.Coupon
        .Create(seller, new CouponTerms(code, 10m, null, null, CouponDuration.Once, null, null, null), products,
            Guid.NewGuid(), s_now);

    [UnitFact]
    public async Task GivenAViewer_WhenTheyListTheCoupons_ThenTheyGetTheSellersOwnArchivedIncludedOldestFirst()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        await _members.CreateAsync(Member.Create(seller, _person, "Ada", "ada@example.com", MemberRole.Viewer, s_now),
            Token);
        var plan = Product.Create(seller, "Pro", null, ProductKind.Plan, _person, s_now);
        var first = Coupon(seller, "FIRST", plan);
        var second = Coupon(seller, "SECOND");
        second.Archive(_person, s_now);
        await _coupons.CreateAsync(first, Token);
        await _coupons.CreateAsync(second, Token);
        await _coupons.CreateAsync(Coupon(Seller.Create("Beta", "BR", s_now), "OTHER"), Token);

        // When
        var result = await Handler().HandleAsync(new ListCouponsQuery
        {
            SellerId = seller.PublicId,
            IdentityId = _person
        }, Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([CouponMessages.Retrieved], result.Messages);
        Assert.Collection(result.Data!.Coupons,
            coupon => Assert.Equal(("FIRST", plan.PublicId), (coupon.Code, Assert.Single(coupon.Products))),
            coupon => Assert.Equal(("SECOND", (DateTimeOffset?)s_now), (coupon.Code, coupon.ArchivedAt)));
    }

    [UnitFact]
    public async Task GivenSomeoneWhoIsNotAMember_WhenTheyListTheCoupons_ThenTheyAreRefused()
    {
        // When
        var result = await Handler().HandleAsync(new ListCouponsQuery
        {
            SellerId = Guid.NewGuid(),
            IdentityId = _person
        }, Token);

        // Then
        Assert.False(result.Success);
    }
}
