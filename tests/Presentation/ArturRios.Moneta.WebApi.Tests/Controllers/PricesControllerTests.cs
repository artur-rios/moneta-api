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

public class PricesControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();

    private async Task<(Seller Seller, Product Plan, Product Book)> CatalogueAsync(WebApiHost<Program> server,
        MemberRole role = MemberRole.Admin)
    {
        var now = DateTimeOffset.UtcNow;
        var seller = Seller.Create($"Shop {Guid.NewGuid():N}"[..24], "BR", now);
        Member.Create(seller, _person, "Ada", $"ada-{Guid.NewGuid():N}@example.com", role, now);
        var plan = Product.Create(seller, "Pro", null, ProductKind.Plan, _person, now);
        var book = Product.Create(seller, "Book", null, ProductKind.OneOff, _person, now);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        context.Products.AddRange(plan, book);
        await context.SaveChangesAsync(Token);

        return (seller, plan, book);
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
    public async Task GivenAPlan_WhenAnAdminPricesChangesAndArchivesIt_ThenTheProductListsThePriceAsSaved()
    {
        // Given
        var server = StartServer();
        var (seller, plan, _) = await CatalogueAsync(server);
        var api = $"/api/sellers/{seller.PublicId}";

        // When
        var created = await SendAsync(server, HttpMethod.Post, $"{api}/products/{plan.PublicId}/prices",
            new { amountBrl = 4990, amountUsd = 999, interval = "Monthly", trialDays = 14, perSeat = true });
        var id = (await JsonAsync(created)).GetProperty("data").GetProperty("id").GetGuid();
        var changed = await SendAsync(server, HttpMethod.Put, $"{api}/prices/{id}",
            new { amountBrl = 5990, interval = "Yearly" });
        var archived = await SendAsync(server, HttpMethod.Post, $"{api}/prices/{id}/archive");

        // Then
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, archived.StatusCode);
        var product = (await JsonAsync(await SendAsync(server, HttpMethod.Get, $"{api}/products")))
            .GetProperty("data").GetProperty("products").EnumerateArray()
            .Single(x => x.GetProperty("id").GetGuid() == plan.PublicId);
        var price = Assert.Single(product.GetProperty("prices").EnumerateArray());
        Assert.Equal((5990, JsonValueKind.Null, "Yearly", false), (price.GetProperty("amountBrl").GetInt64(),
            price.GetProperty("amountUsd").ValueKind, price.GetProperty("interval").GetString(),
            price.GetProperty("perSeat").GetBoolean()));
        Assert.NotEqual(JsonValueKind.Null, price.GetProperty("archivedAt").ValueKind);
        Assert.Equal(3, await QueryDatabaseAsync(server, context => context.ChangeEntries.CountAsync(
            x => x.SellerId == seller.Id && x.RecordId == id && x.RecordKind == ChangeRecordKind.Price, Token)));
    }

    [FunctionalFact]
    public async Task GivenAOneOffProduct_WhenAnAdminGivesItsPriceAnIntervalOrNoAmount_ThenEachIsABadRequest()
    {
        // Given
        var server = StartServer();
        var (seller, _, book) = await CatalogueAsync(server);
        var prices = $"/api/sellers/{seller.PublicId}/products/{book.PublicId}/prices";

        // When
        var interval = await SendAsync(server, HttpMethod.Post, prices, new { amountUsd = 1500, interval = "Monthly" });
        var none = await SendAsync(server, HttpMethod.Post, prices, new { trialDays = 400 });

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, interval.StatusCode);
        Assert.Equal([PriceMessages.OneOffHasPlanTerms], Errors(await JsonAsync(interval)));
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        Assert.Equal([PriceMessages.AmountRequired, PriceMessages.TrialOutOfRange], Errors(await JsonAsync(none)));
    }

    [FunctionalFact]
    public async Task GivenAPriceACheckoutUsed_WhenAnAdminChangesItsAmount_ThenItIsAConflict()
    {
        // Given
        var server = StartServer();
        var (seller, plan, _) = await CatalogueAsync(server);
        var price = Price.Create(plan, new PriceTerms(4990, null, PriceInterval.Monthly, null, false), _person,
            DateTimeOffset.UtcNow);
        price.MarkUsed(DateTimeOffset.UtcNow);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.Attach(plan);
            context.Prices.Add(price);
            await context.SaveChangesAsync(Token);
        }

        // When
        var response = await SendAsync(server, HttpMethod.Put, $"/api/sellers/{seller.PublicId}/prices/{price.PublicId}",
            new { amountBrl = 5990, interval = "Monthly" });

        // Then
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal([PriceMessages.Used], Errors(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenAViewerAndAnUnknownPrice_WhenTheyArchiveIt_ThenItIsForbiddenAndForAnAdminNotFound()
    {
        // Given
        var server = StartServer();
        var (viewers, _, _) = await CatalogueAsync(server, MemberRole.Viewer);
        var (admins, _, _) = await CatalogueAsync(server);

        // When
        var forbidden = await SendAsync(server, HttpMethod.Post,
            $"/api/sellers/{viewers.PublicId}/prices/{Guid.NewGuid()}/archive");
        var missing = await SendAsync(server, HttpMethod.Post,
            $"/api/sellers/{admins.PublicId}/prices/{Guid.NewGuid()}/archive");

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }
}
