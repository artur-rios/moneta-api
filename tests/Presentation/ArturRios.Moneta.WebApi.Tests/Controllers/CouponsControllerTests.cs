using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class CouponsControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();

    private async Task<(Seller Seller, Product Plan)> SellerAsync(WebApiHost<Program> server,
        MemberRole role = MemberRole.Admin)
    {
        var now = DateTimeOffset.UtcNow;
        var seller = Seller.Create($"Shop {Guid.NewGuid():N}"[..24], "BR", now);
        Member.Create(seller, _person, "Ada", $"ada-{Guid.NewGuid():N}@example.com", role, now);
        var plan = Product.Create(seller, "Pro", null, ProductKind.Plan, _person, now);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        context.Products.Add(plan);
        await context.SaveChangesAsync(Token);

        return (seller, plan);
    }

    private Task<HttpResponseMessage> SendAsync(WebApiHost<Program> server, HttpMethod method, string path,
        object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.IssueToken(_person));

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return server.Client.SendAsync(request, Token);
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static string[] Errors(JsonElement envelope) =>
        [.. envelope.GetProperty("errors").EnumerateArray().Select(error => error.GetString()!)];

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheyCreateAProductCouponAndArchiveIt_ThenItIsListedArchivedAndRecorded()
    {
        // Given
        var server = StartServer();
        var (seller, plan) = await SellerAsync(server);
        var coupons = $"/api/sellers/{seller.PublicId}/coupons";

        // When
        var created = await SendAsync(server, HttpMethod.Post, coupons, new
        {
            code = "Launch-2027",
            percentOff = 12.5m,
            duration = "Repeating",
            durationPeriods = 3,
            expiresAt = DateTimeOffset.UtcNow.AddDays(30),
            maxUses = 100,
            products = new[] { plan.PublicId }
        });
        var id = (await JsonAsync(created)).GetProperty("data").GetProperty("coupon").GetProperty("id").GetGuid();
        var archived = await SendAsync(server, HttpMethod.Post, $"{coupons}/{id}/archive");

        // Then
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        var coupon = Assert.Single((await JsonAsync(await SendAsync(server, HttpMethod.Get, coupons)))
            .GetProperty("data").GetProperty("coupons").EnumerateArray());
        Assert.Equal(("Launch-2027", 12.5m, "Repeating", 3), (coupon.GetProperty("code").GetString(),
            coupon.GetProperty("percentOff").GetDecimal(), coupon.GetProperty("duration").GetString(),
            coupon.GetProperty("durationPeriods").GetInt32()));
        Assert.Equal(plan.PublicId, Assert.Single(coupon.GetProperty("products").EnumerateArray()).GetGuid());
        Assert.NotEqual(JsonValueKind.Null, coupon.GetProperty("archivedAt").ValueKind);
        Assert.Equal(2, await QueryDatabaseAsync(server, context => context.ChangeEntries.CountAsync(
            x => x.SellerId == seller.Id && x.RecordId == id && x.RecordKind == ChangeRecordKind.Coupon, Token)));
    }

    [FunctionalFact]
    public async Task GivenACodeInUse_WhenAnAdminCreatesItInAnotherCase_ThenItIsAConflict()
    {
        // Given
        var server = StartServer();
        var (seller, _) = await SellerAsync(server);
        var coupons = $"/api/sellers/{seller.PublicId}/coupons";
        await SendAsync(server, HttpMethod.Post, coupons, new { code = "SAVE10", percentOff = 10, duration = "Once" });

        // When
        var response = await SendAsync(server, HttpMethod.Post, coupons,
            new { code = "save10", amountOff = 500, currency = "BRL", duration = "Forever" });

        // Then
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal([CouponMessages.CodeTaken], Errors(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenAnUnknownProductAndABadCode_WhenAnAdminCreatesACoupon_ThenEachIsABadRequest()
    {
        // Given
        var server = StartServer();
        var (seller, _) = await SellerAsync(server);
        var coupons = $"/api/sellers/{seller.PublicId}/coupons";
        var unknown = Guid.NewGuid();

        // When
        var product = await SendAsync(server, HttpMethod.Post, coupons,
            new { code = "X", percentOff = 10, duration = "Once", products = new[] { unknown } });
        var code = await SendAsync(server, HttpMethod.Post, coupons,
            new { code = "no spaces", percentOff = 10, duration = "Once" });

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, product.StatusCode);
        Assert.Equal([CouponMessages.ProductUnknown(unknown)], Errors(await JsonAsync(product)));
        Assert.Equal(HttpStatusCode.BadRequest, code.StatusCode);
        Assert.Equal([CouponMessages.CodeInvalid], Errors(await JsonAsync(code)));
    }

    [FunctionalFact]
    public async Task GivenAViewer_WhenTheyListAndCreateCoupons_ThenTheyListButCannotCreate()
    {
        // Given
        var server = StartServer();
        var (seller, _) = await SellerAsync(server, MemberRole.Viewer);
        var coupons = $"/api/sellers/{seller.PublicId}/coupons";

        // When
        var listed = await SendAsync(server, HttpMethod.Get, coupons);
        var created = await SendAsync(server, HttpMethod.Post, coupons,
            new { code = "X", percentOff = 10, duration = "Once" });

        // Then
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, created.StatusCode);
    }
}
