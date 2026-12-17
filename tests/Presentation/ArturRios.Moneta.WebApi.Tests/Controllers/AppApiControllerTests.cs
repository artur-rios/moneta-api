using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Jobs;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Infrastructure.Apps;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class AppApiControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();

    private sealed record Shop(Seller Seller, string Key, Price Price, Price PerSeat, Price Archived);

    private async Task<Shop> ShopAsync(WebApiHost<Program> server, SellerState state = SellerState.Active)
    {
        var now = DateTimeOffset.UtcNow;
        var seller = Seller.Create($"Shop {Guid.NewGuid():N}"[..24], "BR", now);
        seller.State = state;
        var integration = Integration.Create(seller, "App", _person, now);
        var (_, key) = integration.IssueKey(_person, now);
        var pro = Product.Create(seller, "Pro", "The pro plan", ProductKind.Plan, _person, now);
        var price = Price.Create(pro, new PriceTerms(1000, 200, PriceInterval.Monthly, 7, false), _person, now);
        var perSeat = Price.Create(pro, new PriceTerms(500, null, PriceInterval.Yearly, null, true), _person, now);
        var archived = Price.Create(pro, new PriceTerms(900, null, PriceInterval.Monthly, null, false), _person, now);
        archived.Archive(_person, now);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        context.Integrations.Add(integration);
        context.Products.Add(pro);
        context.Prices.AddRange(price, perSeat, archived);
        await context.SaveChangesAsync(Token);

        return new Shop(seller, key, price, perSeat, archived);
    }

    private static Task<HttpResponseMessage> SendAsync(WebApiHost<Program> server, HttpMethod method, string path,
        string? key, object? body = null, string? idempotencyKey = null)
    {
        var request = new HttpRequestMessage(method, path);

        if (key is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        if (idempotencyKey is not null)
        {
            request.Headers.Add("Idempotency-Key", idempotencyKey);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return server.Client.SendAsync(request, Token);
    }

    private static object Body(Guid priceId, int quantity = 1, string reference = "user-42") => new
    {
        priceId,
        quantity,
        email = "ada@example.com",
        reference,
        successUrl = "https://app.example.com/ok",
        cancelUrl = "https://app.example.com/back"
    };

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    [FunctionalFact]
    public async Task GivenACatalogue_WhenAnAppReadsIt_ThenItGetsTheLivePricesWithOneAmountPerCurrency()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);

        // When (step 1)
        var response = await SendAsync(server, HttpMethod.Get, "/api/v1/products", shop.Key);

        // Then: data is the list itself (§5.11)
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var product = Assert.Single((await JsonAsync(response)).GetProperty("data").EnumerateArray());
        Assert.Equal(("Pro", "Plan"), (product.GetProperty("name").GetString(), product.GetProperty("kind").GetString()));
        var prices = product.GetProperty("prices").EnumerateArray().ToList();
        Assert.Equal([shop.Price.PublicId, shop.PerSeat.PublicId], prices.Select(x => x.GetProperty("id").GetGuid()));
        Assert.Equal("""[{"currency":"BRL","amount":1000},{"currency":"USD","amount":200}]""",
            prices[0].GetProperty("amounts").GetRawText());
        Assert.Equal(("Monthly", 7, false), (prices[0].GetProperty("interval").GetString(),
            prices[0].GetProperty("trialDays").GetInt32(), prices[0].GetProperty("perSeat").GetBoolean()));
    }

    [FunctionalFact]
    public async Task GivenAnApp_WhenItOpensACheckout_ThenItGets201WithTheCheckoutAndItsPage()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);

        // When (steps 2 to 7)
        var response = await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key,
            Body(shop.PerSeat.PublicId, quantity: 3), "order-1");

        // Then
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var data = (await JsonAsync(response)).GetProperty("data");
        var id = data.GetProperty("id").GetGuid();
        Assert.Equal($"https://moneta.functional.test/checkout/{id}", data.GetProperty("url").GetString());
        Assert.Equal(("Open", 3, "ada@example.com", "user-42"), (data.GetProperty("state").GetString(),
            data.GetProperty("quantity").GetInt32(), data.GetProperty("email").GetString(),
            data.GetProperty("reference").GetString()));
        Assert.Equal("{}", data.GetProperty("metadata").GetRawText());

        foreach (var unset in new[] { "couponCode", "customerId", "currency", "total", "subscriptionId", "billId" })
        {
            Assert.Equal(JsonValueKind.Null, data.GetProperty(unset).ValueKind);
        }

        var stored = await QueryDatabaseAsync(server, context => context.Checkouts.Include(x => x.Price)
            .Include(x => x.Integration).ThenInclude(x => x.ApiKeys).SingleAsync(x => x.PublicId == id, Token));
        Assert.Equal(shop.Seller.Id, stored.SellerId);
        Assert.NotNull(stored.Price.UsedAt);
        Assert.NotNull(Assert.Single(stored.Integration.ApiKeys).LastUsedAt);
        var expiresIn = stored.ExpiresAt - stored.CreatedAt;
        Assert.Equal(TimeSpan.FromHours(24), expiresIn);
    }

    [FunctionalFact]
    public async Task GivenAnIdempotencyKey_WhenTheRequestIsRepeatedEvenAtOnce_ThenOneCheckoutIsCreatedAndReturnedEachTime()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);

        // When: twice at once, then again (AF-09)
        var together = await Task.WhenAll(
            SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key, Body(shop.Price.PublicId), "order-7"),
            SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key, Body(shop.Price.PublicId), "order-7"));
        var again = await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key,
            Body(shop.Price.PublicId), "order-7");

        // Then
        var ids = new List<Guid>();

        foreach (var response in together.Append(again))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            ids.Add((await JsonAsync(response)).GetProperty("data").GetProperty("id").GetGuid());
        }

        Assert.Single(ids.Distinct());
        Assert.Equal(1, await QueryDatabaseAsync(server,
            context => context.Checkouts.CountAsync(x => x.SellerId == shop.Seller.Id, Token)));
    }

    [FunctionalFact]
    public async Task GivenAnIdempotencyKeyUsed_WhenADifferentRequestComesWithIt_ThenItIsRefusedWith422()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);
        await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key, Body(shop.Price.PublicId), "order-8");

        // When (AF-10)
        var response = await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key,
            Body(shop.Price.PublicId, reference: "someone-else"), "order-8");

        // Then
        Assert.Equal((HttpStatusCode)422, response.StatusCode);
        Assert.Equal(1, await QueryDatabaseAsync(server,
            context => context.Checkouts.CountAsync(x => x.SellerId == shop.Seller.Id, Token)));
    }

    [FunctionalFact]
    public async Task GivenARefusedRequest_WhenItIsRepeatedWithTheSameKeyAfterAFix_ThenTheFixedRequestRuns()
    {
        // Given: refusals are not recorded
        var server = StartServer();
        var shop = await ShopAsync(server);
        var refused = await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key,
            Body(shop.Archived.PublicId), "order-9");

        // When
        var opened = await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key,
            Body(shop.Price.PublicId), "order-9");

        // Then
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Created), (refused.StatusCode, opened.StatusCode));
    }

    [FunctionalFact]
    public async Task GivenAnIdempotencyKeyOver255Characters_WhenSent_ThenItIsRefusedWith400()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);

        // When
        var response = await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key,
            Body(shop.Price.PublicId), new string('k', 256));

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenRefusals_WhenAnAppOpensCheckouts_ThenEachAnswersWithItsStatus()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);
        var other = await ShopAsync(server);
        var suspended = await ShopAsync(server, SellerState.Suspended);

        // When, Then
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", null,
            Body(shop.Price.PublicId))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts",
            "mk_unknown", Body(shop.Price.PublicId))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts",
            suspended.Key, Body(suspended.Price.PublicId))).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(server, HttpMethod.Get, "/api/v1/products",
            suspended.Key)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key,
            Body(other.Price.PublicId))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key,
            Body(shop.Archived.PublicId))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts",
            shop.Key, Body(shop.Price.PublicId, quantity: 2))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(server, HttpMethod.Get, "/api/v1/products",
            Fixture.IssueToken(_person))).StatusCode);
    }

    [FunctionalFact]
    public async Task GivenExpiredRecords_WhenThePurgeRuns_ThenOnlyTheExpiredAreRemoved()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);
        await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key, Body(shop.Price.PublicId), "live");
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.IdempotencyRecords.Add(new IdempotencyRecord
            {
                SellerId = shop.Seller.Id,
                Key = "old",
                RequestHash = [1],
                StatusCode = 201,
                Response = "{}",
                CreatedAt = DateTimeOffset.UtcNow.AddDays(-2),
                ExpiresAt = DateTimeOffset.UtcNow.AddDays(-1)
            });
            await context.SaveChangesAsync(Token);
        }

        // When
        await using (var scope = server.Services.CreateAsyncScope())
        {
            await new PurgeIdempotencyRecordsJob(scope.ServiceProvider.GetRequiredService<AppDbContext>(),
                TimeProvider.System).RunAsync(Token);
        }

        // Then
        Assert.Equal(["live"], await QueryDatabaseAsync(server, context => context.IdempotencyRecords
            .Where(x => x.SellerId == shop.Seller.Id).Select(x => x.Key).ToListAsync(Token)));
    }

    private async Task<Guid> OpenAsync(WebApiHost<Program> server, Shop shop)
    {
        var opened = await SendAsync(server, HttpMethod.Post, "/api/v1/checkouts", shop.Key, Body(shop.Price.PublicId));
        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);

        return (await JsonAsync(opened)).GetProperty("data").GetProperty("id").GetGuid();
    }

    [FunctionalFact]
    public async Task GivenAnOpenCheckout_WhenTheAppCancelsIt_ThenItGets200AndARepeatWithTheSameKeyGetsTheSameAnswer()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);
        var id = await OpenAsync(server, shop);

        // When (UC-25 steps 1 to 4, AF-04)
        var canceled = await SendAsync(server, HttpMethod.Post, $"/api/v1/checkouts/{id}/cancel", shop.Key,
            idempotencyKey: "cancel-1");
        var repeated = await SendAsync(server, HttpMethod.Post, $"/api/v1/checkouts/{id}/cancel", shop.Key,
            idempotencyKey: "cancel-1");
        var again = await SendAsync(server, HttpMethod.Post, $"/api/v1/checkouts/{id}/cancel", shop.Key,
            idempotencyKey: "cancel-2");

        // Then
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK, HttpStatusCode.Conflict),
            (canceled.StatusCode, repeated.StatusCode, again.StatusCode));
        var data = (await JsonAsync(canceled)).GetProperty("data");
        Assert.Equal((id, "Canceled"), (data.GetProperty("id").GetGuid(), data.GetProperty("state").GetString()));
        var replayed = (await JsonAsync(repeated)).GetProperty("data");
        Assert.Equal((id, "Canceled"),
            (replayed.GetProperty("id").GetGuid(), replayed.GetProperty("state").GetString()));
        Assert.Equal(CheckoutState.Canceled, await QueryDatabaseAsync(server,
            context => context.Checkouts.Where(x => x.PublicId == id).Select(x => x.State).SingleAsync(Token)));
        Assert.Equal(1, await QueryDatabaseAsync(server, context => context.Events.CountAsync(
            x => x.SellerId == shop.Seller.Id && x.Type == EventTypes.CheckoutCanceled, Token)));
    }

    [FunctionalFact]
    public async Task GivenRefusals_WhenAnAppCancelsCheckouts_ThenEachAnswersWithItsStatus()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);
        var other = await ShopAsync(server);
        var id = await OpenAsync(server, shop);
        var path = $"/api/v1/checkouts/{id}/cancel";

        // When, Then (AF-01, AF-02)
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(server, HttpMethod.Post, path, null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await SendAsync(server, HttpMethod.Post, path, "mk_unknown")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(server, HttpMethod.Post, path, other.Key)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(server, HttpMethod.Post,
            $"/api/v1/checkouts/{Guid.NewGuid()}/cancel", shop.Key)).StatusCode);
        Assert.Equal(CheckoutState.Open, await QueryDatabaseAsync(server,
            context => context.Checkouts.Where(x => x.PublicId == id).Select(x => x.State).SingleAsync(Token)));
    }

    [FunctionalFact]
    public async Task GivenACheckoutPastItsExpiry_WhenTheSchedulerRuns_ThenItExpiresAndTheAppIsTold()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);
        var id = await OpenAsync(server, shop);
        var later = new FakeTimeProvider(DateTimeOffset.UtcNow.AddHours(25));

        // When (UC-25 expiry)
        await using (var scope = server.Services.CreateAsyncScope())
        {
            await new ExpireCheckoutsJob(scope.ServiceProvider.GetRequiredService<CheckoutPages>(),
                scope.ServiceProvider.GetRequiredService<CheckoutEndings>(), later,
                NullLogger<ExpireCheckoutsJob>.Instance).RunAsync(Token);
        }

        // Then
        Assert.Equal(CheckoutState.Expired, await QueryDatabaseAsync(server,
            context => context.Checkouts.Where(x => x.PublicId == id).Select(x => x.State).SingleAsync(Token)));
        Assert.Equal(1, await QueryDatabaseAsync(server, context => context.Events.CountAsync(
            x => x.SellerId == shop.Seller.Id && x.Type == EventTypes.CheckoutExpired, Token)));
    }

    [FunctionalFact]
    public async Task GivenAnOpenCheckout_WhenTheAppReadsIt_ThenItGets200WithTheCheckout()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);
        var id = await OpenAsync(server, shop);

        // When (§5.9, FR-CK-21)
        var read = await SendAsync(server, HttpMethod.Get, $"/api/v1/checkouts/{id}", shop.Key);

        // Then
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var data = (await JsonAsync(read)).GetProperty("data");
        Assert.Equal((id, "Open", shop.Price.PublicId, "user-42"),
            (data.GetProperty("id").GetGuid(), data.GetProperty("state").GetString(),
                data.GetProperty("priceId").GetGuid(), data.GetProperty("reference").GetString()));
        Assert.EndsWith($"/checkout/{id}", data.GetProperty("url").GetString());
    }

    [FunctionalFact]
    public async Task GivenAnOpenCheckoutPastItsExpiry_WhenTheAppReadsIt_ThenItReadsExpired()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);
        var id = await OpenAsync(server, shop);
        await QueryDatabaseAsync(server, context => context.Checkouts.Where(x => x.PublicId == id)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Token));

        // When
        var read = await SendAsync(server, HttpMethod.Get, $"/api/v1/checkouts/{id}", shop.Key);

        // Then
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal("Expired", (await JsonAsync(read)).GetProperty("data").GetProperty("state").GetString());
    }

    [FunctionalFact]
    public async Task GivenAnotherSellersKeyOrNone_WhenItReadsTheCheckout_ThenItIsRefused()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);
        var other = await ShopAsync(server);
        var id = await OpenAsync(server, shop);
        var path = $"/api/v1/checkouts/{id}";

        // When, Then (FR-AU-07)
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(server, HttpMethod.Get, path, null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(server, HttpMethod.Get, path, other.Key)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(server, HttpMethod.Get,
            $"/api/v1/checkouts/{Guid.NewGuid()}", shop.Key)).StatusCode);
    }
}
