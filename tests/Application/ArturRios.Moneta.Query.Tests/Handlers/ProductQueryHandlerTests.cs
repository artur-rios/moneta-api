using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Handlers;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;

namespace ArturRios.Moneta.Query.Tests.Handlers;

public class ProductQueryHandlerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<Product, long> _products = new();
    private readonly AsyncFakeRepository<Price, long> _prices = new();
    private readonly Guid _person = Guid.NewGuid();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private ListProductsQueryHandler Handler() =>
        new(new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _products, _prices);

    [UnitFact]
    public async Task GivenAViewer_WhenTheyListTheProducts_ThenTheyGetTheSellersOwnArchivedIncludedOldestFirst()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        await _members.CreateAsync(Member.Create(seller, _person, "Ada", "ada@example.com", MemberRole.Viewer, s_now),
            Token);
        var plan = Product.Create(seller, "Pro", "All", ProductKind.Plan, _person, s_now);
        var book = Product.Create(seller, "Book", null, ProductKind.OneOff, _person, s_now);
        book.Archive(_person, s_now);
        await _products.CreateAsync(plan, Token);
        await _products.CreateAsync(book, Token);
        var monthly = Price.Create(plan, new PriceTerms(4990, null, PriceInterval.Monthly, null, false), _person, s_now);
        var yearly = Price.Create(plan, new PriceTerms(49900, 9900, PriceInterval.Yearly, 7, true), _person, s_now);
        yearly.Archive(_person, s_now);
        await _prices.CreateAsync(monthly, Token);
        await _prices.CreateAsync(yearly, Token);
        await _products.CreateAsync(Product.Create(Seller.Create("Beta", "BR", s_now), "Other", null,
            ProductKind.Plan, _person, s_now), Token);

        // When
        var result = await Handler().HandleAsync(new ListProductsQuery
        {
            SellerId = seller.PublicId,
            IdentityId = _person
        }, Token);

        // Then
        Assert.True(result.Success, string.Join(", ", result.Errors));
        Assert.Equal([ProductMessages.Retrieved], result.Messages);
        Assert.Collection(result.Data!.Products,
            product =>
            {
                Assert.Equal((plan.PublicId, "Pro", ProductKind.Plan, (DateTimeOffset?)null),
                    (product.Id, product.Name, product.Kind, product.ArchivedAt));
                Assert.Collection(product.Prices,
                    price => Assert.Equal((monthly.PublicId, (long?)4990, PriceInterval.Monthly),
                        (price.Id, price.AmountBrl, price.Interval!.Value)),
                    price => Assert.Equal((yearly.PublicId, (int?)7, true, (DateTimeOffset?)s_now),
                        (price.Id, price.TrialDays, price.PerSeat, price.ArchivedAt)));
            },
            product =>
            {
                Assert.Equal((book.PublicId, (DateTimeOffset?)s_now), (product.Id, product.ArchivedAt));
                Assert.Empty(product.Prices);
            });
    }

    [UnitFact]
    public async Task GivenSomeoneWhoIsNotAMember_WhenTheyListTheProducts_ThenTheyAreRefused()
    {
        // When
        var result = await Handler().HandleAsync(new ListProductsQuery
        {
            SellerId = Guid.NewGuid(),
            IdentityId = _person
        }, Token);

        // Then
        Assert.False(result.Success);
    }
}
