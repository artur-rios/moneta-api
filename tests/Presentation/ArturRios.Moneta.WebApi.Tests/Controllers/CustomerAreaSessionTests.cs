using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using ArturRios.Jwt;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Infrastructure.Configuration;
using ArturRios.Moneta.Infrastructure.Customers;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

/// <summary>
///     UC-37: an app's session link opens the customer's area once, and the session's token reaches the API. UC-38: a
///     customer asks for the link by email.
/// </summary>
public class CustomerAreaSessionTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();

    private sealed record Shop(Seller Seller, string Key, Customer Customer);

    private async Task<Shop> ShopAsync(WebApiHost<Program> server, SellerState state = SellerState.Active)
    {
        var now = DateTimeOffset.UtcNow;
        var seller = Seller.Create($"Shop {Guid.NewGuid():N}"[..24], "BR", now);
        seller.State = state;
        var integration = Integration.Create(seller, "App", _person, now);
        var (_, key) = integration.IssueKey(_person, now);
        var customer = Customer.Create(seller, $"ada.{Guid.NewGuid():N}@example.com", "Ada", "BR", "user-42", now);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        context.Integrations.Add(integration);
        context.Customers.Add(customer);
        await context.SaveChangesAsync(Token);

        return new Shop(seller, key, customer);
    }

    private static Task<HttpResponseMessage> SendAsync(WebApiHost<Program> server, string path, string? key,
        object body)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(body) };

        if (key is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        }

        return server.Client.SendAsync(request, Token);
    }

    private static Task<HttpResponseMessage> AskAsync(WebApiHost<Program> server, string? key, Guid customerId,
        string? returnUrl = "https://app.example.com/account") =>
        SendAsync(server, $"/api/v1/customers/{customerId}/session-links", key, new { returnUrl });

    private static Task<HttpResponseMessage> OpenAsync(WebApiHost<Program> server, string token) =>
        SendAsync(server, "/api/customer-area/sessions", null, new { token });

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("data");

    private static async Task<string> LinkTokenAsync(HttpResponseMessage response)
    {
        var url = new Uri((await DataAsync(response)).GetProperty("url").GetString()!);

        return url.Segments[^1];
    }

    private static async Task<CustomerSessionOwner?> ResolveAsync(WebApiHost<Program> server, string token,
        TimeProvider? clock = null, CustomerSessionTokens? tokens = null)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var resolver = clock is null && tokens is null
            ? services.GetRequiredService<ICustomerSessionResolver>()
            : new CustomerSessionResolver(services.GetRequiredService<AppDbContext>(),
                tokens ?? services.GetRequiredService<CustomerSessionTokens>(),
                services.GetRequiredService<CustomerSessionLimits>(), clock ?? TimeProvider.System);

        return await resolver.ResolveAsync(token, Token);
    }

    [FunctionalFact]
    public async Task GivenACustomer_WhenTheAppAsksForALinkAndTheCustomerOpensIt_ThenTheirSessionReachesTheApi()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);

        // When (steps 2 to 4)
        var asked = await AskAsync(server, shop.Key, shop.Customer.PublicId);
        var link = await DataAsync(asked);
        var linkToken = new Uri(link.GetProperty("url").GetString()!).Segments[^1];
        var opened = await OpenAsync(server, linkToken);

        // Then
        Assert.Equal(HttpStatusCode.Created, asked.StatusCode);
        Assert.StartsWith("https://moneta.functional.test/customer-area/link/", link.GetProperty("url").GetString());
        Assert.InRange(link.GetProperty("expiresAt").GetDateTimeOffset() - DateTimeOffset.UtcNow,
            TimeSpan.FromMinutes(14), TimeSpan.FromMinutes(15));
        var stored = await QueryDatabaseAsync(server, context => context.SessionLinks.AsNoTracking()
            .SingleAsync(x => x.CustomerId == shop.Customer.Id, Token));
        Assert.Equal(InvitationTokens.Hash(linkToken), stored.TokenHash);
        Assert.NotNull(stored.UsedAt);

        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        var session = await DataAsync(opened);
        Assert.Equal((shop.Customer.PublicId, shop.Seller.PublicId, shop.Seller.Name, "https://app.example.com/account"),
            (session.GetProperty("customerId").GetGuid(), session.GetProperty("sellerId").GetGuid(),
                session.GetProperty("sellerName").GetString(), session.GetProperty("returnUrl").GetString()));
        var owner = await ResolveAsync(server, session.GetProperty("token").GetString()!);
        Assert.Equal((shop.Customer.PublicId, shop.Seller.PublicId), (owner!.CustomerId, owner.SellerId));
    }

    [FunctionalFact]
    public async Task GivenAnOpenedLink_WhenItIsOpenedAgain_ThenItIsGone()
    {
        // AF-03
        var server = StartServer();
        var shop = await ShopAsync(server);
        var linkToken = await LinkTokenAsync(await AskAsync(server, shop.Key, shop.Customer.PublicId));
        await OpenAsync(server, linkToken);

        var again = await OpenAsync(server, linkToken);

        Assert.Equal(HttpStatusCode.Gone, again.StatusCode);
        Assert.Equal(1, await QueryDatabaseAsync(server, context => context.CustomerSessions
            .CountAsync(x => x.CustomerId == shop.Customer.Id, Token)));
    }

    [FunctionalFact]
    public async Task GivenAnExpiredLink_WhenItIsOpened_ThenItIsGone()
    {
        // AF-03
        var server = StartServer();
        var shop = await ShopAsync(server);
        var (link, token) = SessionLink.Create(shop.Customer, null, TimeSpan.FromMinutes(15),
            DateTimeOffset.UtcNow.AddMinutes(-16));
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.Attach(shop.Customer);
            context.SessionLinks.Add(link);
            await context.SaveChangesAsync(Token);
        }

        var opened = await OpenAsync(server, token);

        Assert.Equal(HttpStatusCode.Gone, opened.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenTwoRequestsWithOneLink_WhenBothOpenIt_ThenOneSessionOpens()
    {
        // FR-AU-10: the link works once, even for two requests at once.
        var server = StartServer();
        var shop = await ShopAsync(server);
        var linkToken = await LinkTokenAsync(await AskAsync(server, shop.Key, shop.Customer.PublicId));
        await using var first = server.Services.CreateAsyncScope();
        await using var second = server.Services.CreateAsyncScope();
        var hash = InvitationTokens.Hash(linkToken);
        var seenByFirst = await first.ServiceProvider.GetRequiredService<AppDbContext>().SessionLinks
            .Include(x => x.Customer).SingleAsync(x => x.TokenHash == hash, Token);
        var seenBySecond = await second.ServiceProvider.GetRequiredService<AppDbContext>().SessionLinks
            .Include(x => x.Customer).SingleAsync(x => x.TokenHash == hash, Token);
        var now = DateTimeOffset.UtcNow;

        var one = await first.ServiceProvider.GetRequiredService<ICustomerSessions>()
            .OpenAsync(seenByFirst, now, Token);
        var other = await second.ServiceProvider.GetRequiredService<ICustomerSessions>()
            .OpenAsync(seenBySecond, now, Token);

        Assert.NotNull(one);
        Assert.Null(other);
        Assert.Equal(1, await QueryDatabaseAsync(server, context => context.CustomerSessions
            .CountAsync(x => x.CustomerId == shop.Customer.Id, Token)));
    }

    [FunctionalFact]
    public async Task GivenASessionIdleFor30Minutes_WhenItsTokenIsUsed_ThenTheSessionHasEnded()
    {
        // FR-AU-11
        var server = StartServer();
        var shop = await ShopAsync(server);
        var linkToken = await LinkTokenAsync(await AskAsync(server, shop.Key, shop.Customer.PublicId));
        var token = (await DataAsync(await OpenAsync(server, linkToken))).GetProperty("token").GetString()!;
        var openedAt = DateTimeOffset.UtcNow;

        Assert.NotNull(await ResolveAsync(server, token, new FakeTimeProvider(openedAt.AddMinutes(29))));
        var idle = await ResolveAsync(server, token, new FakeTimeProvider(openedAt.AddMinutes(29).AddMinutes(31)));

        Assert.Null(idle);
        Assert.NotNull(await QueryDatabaseAsync(server, context => context.CustomerSessions.AsNoTracking()
            .Where(x => x.CustomerId == shop.Customer.Id).Select(x => x.EndedAt).SingleAsync(Token)));
        Assert.Null(await ResolveAsync(server, token));
    }

    [FunctionalFact]
    public async Task GivenARotatedSigningKey_WhenATokenSignedUnderThePreviousOneIsUsed_ThenItIsStillAccepted()
    {
        var server = StartServer();
        var shop = await ShopAsync(server);
        var linkToken = await LinkTokenAsync(await AskAsync(server, shop.Key, shop.Customer.PublicId));
        var token = (await DataAsync(await OpenAsync(server, linkToken))).GetProperty("token").GetString()!;
        var current = server.Services.GetRequiredService<CustomerSessionSettings>();
        var jwt = server.Services.GetRequiredService<JwtHandler>();
        var rotated = new CustomerSessionTokens(
            current with { SigningKey = "a-new-customer-session-signing-key-of-32+", PreviousSigningKey = current.SigningKey },
            jwt);
        var withdrawn = new CustomerSessionTokens(
            current with { SigningKey = "a-new-customer-session-signing-key-of-32+", PreviousSigningKey = null }, jwt);

        Assert.NotNull(await ResolveAsync(server, token, tokens: rotated));
        Assert.Null(await ResolveAsync(server, token, tokens: withdrawn));
    }

    [FunctionalFact]
    public async Task GivenATokenSignedWithAnotherKey_WhenItIsUsed_ThenNoSessionIsFound()
    {
        var server = StartServer();
        var current = server.Services.GetRequiredService<CustomerSessionSettings>();
        var forger = new CustomerSessionTokens(
            current with { SigningKey = "somebody-elses-signing-key-of-32-chars+", PreviousSigningKey = null },
            server.Services.GetRequiredService<JwtHandler>());

        Assert.Null(await ResolveAsync(server, forger.Issue(Guid.NewGuid())));
        Assert.Null(await ResolveAsync(server, "not.a.token"));
    }

    [FunctionalFact]
    public async Task GivenATokenOfOurKeyIssuedForAnotherAudience_WhenItIsUsed_ThenNoSessionIsFound()
    {
        var server = StartServer();
        var shop = await ShopAsync(server);
        var linkToken = await LinkTokenAsync(await AskAsync(server, shop.Key, shop.Customer.PublicId));
        var token = (await DataAsync(await OpenAsync(server, linkToken))).GetProperty("token").GetString()!;
        var owner = await ResolveAsync(server, token);
        var settings = server.Services.GetRequiredService<CustomerSessionSettings>();
        var key = CustomerSessionTokens.Key(settings.SigningKey);
        var elsewhere = server.Services.GetRequiredService<JwtHandler>().CreateToken(new JwtConfiguration(3600,
            CustomerSessionTokens.Issuer, "another-audience", string.Empty,
            new Dictionary<string, string> { [CustomerSessionTokens.SessionClaim] = owner!.SessionId.ToString() })
        {
            Keys = [key],
            SigningKeyId = key.Id
        });

        Assert.Null(await ResolveAsync(server, elsewhere));
    }

    [FunctionalFact]
    public async Task GivenACustomerOfAnotherSeller_WhenAnAppAsksForTheirLink_ThenItGets404()
    {
        // AF-02, NFR-13
        var server = StartServer();
        var shop = await ShopAsync(server);
        var other = await ShopAsync(server);

        var response = await AskAsync(server, shop.Key, other.Customer.PublicId);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, await QueryDatabaseAsync(server, context => context.SessionLinks
            .CountAsync(x => x.CustomerId == other.Customer.Id, Token)));
    }

    [FunctionalFact]
    public async Task GivenNoKeyASuspendedSellerOrAnHttpReturnAddress_WhenAnAppAsksForALink_ThenItIsRefused()
    {
        // AF-01, AF-04
        var server = StartServer();
        var shop = await ShopAsync(server);
        var suspended = await ShopAsync(server, SellerState.Suspended);

        Assert.Equal(HttpStatusCode.Unauthorized,
            (await AskAsync(server, null, shop.Customer.PublicId)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await AskAsync(server, suspended.Key, suspended.Customer.PublicId)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await AskAsync(server, shop.Key, shop.Customer.PublicId, "http://app.example.com/")).StatusCode);
    }

    // UC-38.

    private static Task<HttpResponseMessage> RequestAsync(WebApiHost<Program> server, Guid sellerId, string email) =>
        SendAsync(server, $"/api/customer-area/{sellerId}/links", null, new { email });

    /// <summary>Waits for Hermes to have been handed <paramref name="count" /> emails, which happens after the answer.</summary>
    private async Task HermesReceivedAsync(int count)
    {
        for (var attempt = 0; attempt < 500 && Fixture.Hermes.Bodies.Count < count; attempt++)
        {
            await Task.Delay(10, Token);
        }

        Assert.Equal(count, Fixture.Hermes.Bodies.Count);
    }

    private async Task<OutgoingEmailState> EmailStateAsync(WebApiHost<Program> server, string to)
    {
        var state = OutgoingEmailState.Pending;

        for (var attempt = 0; attempt < 500 && state == OutgoingEmailState.Pending; attempt++)
        {
            state = (await QueryDatabaseAsync(server, context => context.OutgoingEmails.AsNoTracking()
                .Where(x => x.To == to).ToListAsync(Token))).Single().State;

            if (state == OutgoingEmailState.Pending)
            {
                await Task.Delay(10, Token);
            }
        }

        return state;
    }

    private async Task<(string To, string Subject, string Link)> EmailedAsync()
    {
        await HermesReceivedAsync(1);
        var sent = JsonDocument.Parse(Assert.Single(Fixture.Hermes.Bodies)).RootElement;
        var body = sent.GetProperty("body").GetString()!;
        var link = body.Split('\n').Select(x => x.Trim()).Single(x => x.StartsWith("https://"));

        return (sent.GetProperty("to").GetString()!, sent.GetProperty("subject").GetString()!, link);
    }

    [FunctionalFact]
    public async Task GivenACustomer_WhenTheyAskForALinkByEmailAndOpenIt_ThenTheirAreaOpens()
    {
        // Given
        var server = StartServer();
        var shop = await ShopAsync(server);

        // When (steps 1 to 4)
        var asked = await RequestAsync(server, shop.Seller.PublicId, shop.Customer.Email!.ToUpperInvariant());
        var emailed = await EmailedAsync();
        var opened = await OpenAsync(server, new Uri(emailed.Link).Segments[^1]);

        // Then
        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        Assert.Equal((shop.Customer.Email, $"{shop.Seller.Name}: seu link de acesso"), (emailed.To, emailed.Subject));
        Assert.StartsWith("https://moneta.functional.test/customer-area/link/", emailed.Link);
        Assert.EndsWith($"?seller={shop.Seller.PublicId}", emailed.Link);
        Assert.Equal(OutgoingEmailState.Sent, await EmailStateAsync(server, shop.Customer.Email!));

        Assert.Equal(HttpStatusCode.Created, opened.StatusCode);
        var session = await DataAsync(opened);
        Assert.Equal(shop.Customer.PublicId, session.GetProperty("customerId").GetGuid());
        Assert.Equal(JsonValueKind.Null, session.GetProperty("returnUrl").ValueKind);
    }

    private static async Task<string> WithoutTimestampAsync(HttpResponseMessage response)
    {
        var body = JsonNode.Parse(await response.Content.ReadAsStringAsync(Token))!.AsObject();
        body.Remove("timestamp");

        return body.ToJsonString();
    }

    [FunctionalFact]
    public async Task GivenAnEmailThatIsNotTheSellersCustomers_WhenAskedFor_ThenTheAnswerIsTheSameAndNothingIsSent()
    {
        // AF-01 (FR-CA-02)
        var server = StartServer();
        var shop = await ShopAsync(server);
        var other = await ShopAsync(server);

        var known = await RequestAsync(server, shop.Seller.PublicId, shop.Customer.Email!);
        await HermesReceivedAsync(1);
        Fixture.Hermes.Reset();
        var unknown = await RequestAsync(server, shop.Seller.PublicId, $"nobody.{Guid.NewGuid():N}@example.com");
        var otherSellers = await RequestAsync(server, shop.Seller.PublicId, other.Customer.Email!);
        var noSeller = await RequestAsync(server, Guid.NewGuid(), shop.Customer.Email!);

        var expected = await WithoutTimestampAsync(known);
        foreach (var answer in new[] { unknown, otherSellers, noSeller })
        {
            Assert.Equal(HttpStatusCode.Accepted, answer.StatusCode);
            Assert.Equal(expected, await WithoutTimestampAsync(answer));
        }

        Assert.Empty(Fixture.Hermes.Bodies);
        Assert.Equal(0, await QueryDatabaseAsync(server, context => context.SessionLinks
            .CountAsync(x => x.CustomerId == other.Customer.Id, Token)));
    }

    [FunctionalFact]
    public async Task GivenAnInvalidAddress_WhenAskedFor_ThenAValidOneIsAskedFor()
    {
        // AF-03
        var server = StartServer();

        var answer = await RequestAsync(server, Guid.NewGuid(), "not-an-address");

        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Contains("Enter a valid email address.", await answer.Content.ReadAsStringAsync(Token));
    }

    [FunctionalFact]
    public async Task GivenOneEmailAskedForFiveTimes_WhenAskedAgainFromAnotherSeller_ThenItWaits()
    {
        // NFR-11: an email's budget, whoever asks and whether or not it is a customer's.
        var server = StartServer();
        var shop = await ShopAsync(server);

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Accepted,
                (await RequestAsync(server, shop.Seller.PublicId, shop.Customer.Email!)).StatusCode);
        }

        var refused = await RequestAsync(server, Guid.NewGuid(), shop.Customer.Email!);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("300", refused.Headers.GetValues("Retry-After").Single());
        await HermesReceivedAsync(5);
    }

    [FunctionalFact]
    public async Task GivenASlowHermes_WhenACustomerAsksForALink_ThenTheAnswerDoesNotWaitForItAndTheLinkIsStillSent()
    {
        // AF-01: a customer's answer comes as soon as a stranger's, however long Hermes takes.
        var server = StartServer();
        var shop = await ShopAsync(server);
        Fixture.Hermes.Answer("POST /api/emails", _ =>
        {
            Thread.Sleep(TimeSpan.FromSeconds(3));

            return new FakeAnswer(200);
        });

        var watch = Stopwatch.StartNew();
        var asked = await RequestAsync(server, shop.Seller.PublicId, shop.Customer.Email!);
        watch.Stop();

        Assert.Equal(HttpStatusCode.Accepted, asked.StatusCode);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"The answer took {watch.Elapsed}.");
        Assert.Equal(OutgoingEmailState.Sent, await EmailStateAsync(server, shop.Customer.Email!));
    }
}
