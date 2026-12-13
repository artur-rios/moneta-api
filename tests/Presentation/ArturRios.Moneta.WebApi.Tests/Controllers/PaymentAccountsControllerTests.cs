using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Billing.Gateway;
using ArturRios.Billing.Testing;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class PaymentAccountsControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();
    private readonly FakePaymentGatewayFactory _fake = new("fake");
    private readonly FakePaymentGatewayFactory _other = new("other", ["BRL"]);

    /// <summary>The server with the two fake companies in place of the real ones.</summary>
    private WebApiHost<Program> FakeCompaniesServer() => StartServer(options => options.ConfigureServices = services =>
    {
        services.RemoveAll<IPaymentGatewayFactory>();
        services.AddSingleton<IPaymentGatewayFactory>(_fake);
        services.AddSingleton<IPaymentGatewayFactory>(_other);
    });

    private async Task<Seller> SellerAsync(WebApiHost<Program> server, MemberRole role = MemberRole.Owner)
    {
        var seller = Seller.Create($"Pay {Guid.NewGuid():N}"[..24], "BR", DateTimeOffset.UtcNow);
        Member.Create(seller, _person, "Ada", $"ada-{Guid.NewGuid():N}@example.com", role, DateTimeOffset.UtcNow);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        await context.SaveChangesAsync(Token);

        return seller;
    }

    private HttpRequestMessage Request(HttpMethod method, string path, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.IssueToken(_person));

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private Task<HttpResponseMessage> ConnectAsync(WebApiHost<Program> server, Seller seller, string company,
        Dictionary<string, string?> credentials) =>
        server.Client.SendAsync(Request(HttpMethod.Post, $"/api/sellers/{seller.PublicId}/payment-accounts",
            new { company, credentials }), Token);

    private static Dictionary<string, string?> Account(string account) =>
        new() { [FakePaymentGatewayFactory.AccountField] = account };

    private FakePaymentGateway Gateway(FakePaymentGatewayFactory factory, string account) =>
        (FakePaymentGateway)factory.Create(Account(account)!).Value!;

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static string[] Errors(JsonElement envelope) =>
        [.. envelope.GetProperty("errors").EnumerateArray().Select(error => error.GetString()!)];

    private static Task<List<PaymentOrderEntry>> OrdersAsync(WebApiHost<Program> server, Seller seller) =>
        QueryDatabaseAsync(server, context => context.PaymentOrderEntries
            .Where(x => x.SellerId == seller.Id).Include(x => x.PaymentAccount)
            .OrderBy(x => x.Method).ThenBy(x => x.Currency).ThenBy(x => x.Position).ToListAsync(Token));

    [FunctionalFact]
    public async Task GivenAnOwner_WhenTheyConnectAnAccount_ThenItIsStoredEncryptedOrderedAndListedWithItsAddress()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server);
        var account = $"acct_{Guid.NewGuid():N}";

        // When
        var connected = await ConnectAsync(server, seller, "fake", Account(account));

        // Then
        Assert.Equal(HttpStatusCode.Created, connected.StatusCode);
        var data = (await JsonAsync(connected)).GetProperty("data");
        var id = data.GetProperty("id").GetGuid();
        Assert.Equal($"https://moneta-api.functional.test/webhooks/fake/{id}",
            data.GetProperty("notificationAddress").GetString());
        Assert.Equal(["Card"], data.GetProperty("methods").EnumerateArray().Select(x => x.GetString()));
        Assert.Equal(["BRL", "USD"], data.GetProperty("currencies").EnumerateArray().Select(x => x.GetString()));

        var stored = await QueryDatabaseAsync(server, context => context.PaymentAccounts.SingleAsync(
            x => x.PublicId == id, Token));
        Assert.StartsWith("v1:", stored.Credentials);
        Assert.DoesNotContain(account, stored.Credentials);
        Assert.Equal(1, stored.KeyVersion);
        Assert.Equal(seller.Id, stored.SellerId);

        Assert.Equal([(PaymentMethodKind.Card, "BRL", 1), (PaymentMethodKind.Card, "USD", 1)],
            (await OrdersAsync(server, seller)).Select(x => (x.Method, x.Currency.Trim(), x.Position)));
        var change = await QueryDatabaseAsync(server, context => context.ChangeEntries.SingleAsync(
            x => x.SellerId == seller.Id, Token));
        Assert.Equal((ChangeRecordKind.PaymentAccount, id, _person), (change.RecordKind, change.RecordId, change.Actor));
        Assert.DoesNotContain(account, change.After);

        var listed = await JsonAsync(await server.Client.SendAsync(
            Request(HttpMethod.Get, $"/api/sellers/{seller.PublicId}/payment-accounts"), Token));
        var only = Assert.Single(listed.GetProperty("data").GetProperty("accounts").EnumerateArray());
        Assert.Equal(id, only.GetProperty("id").GetGuid());
        Assert.Equal(account, Assert.Single(only.GetProperty("credentials").EnumerateArray()).GetProperty("shown")
            .GetString());
    }

    [FunctionalFact]
    public async Task GivenAConnectedCompany_WhenTheOwnerConnectsItAgain_ThenItIsAConflict()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server);
        Assert.Equal(HttpStatusCode.Created,
            (await ConnectAsync(server, seller, "fake", Account($"acct_{Guid.NewGuid():N}"))).StatusCode);

        // When
        var again = await ConnectAsync(server, seller, "fake", Account($"acct_{Guid.NewGuid():N}"));

        // Then
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal([PaymentAccountMessages.CompanyTaken], Errors(await JsonAsync(again)));
    }

    [FunctionalFact]
    public async Task GivenTwoCompaniesConnectedAtOnce_WhenBothAreSaved_ThenEachHasItsOwnPlaceInTheOrder()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server);

        // When
        var answers = await Task.WhenAll(
            ConnectAsync(server, seller, "fake", Account($"acct_{Guid.NewGuid():N}")),
            ConnectAsync(server, seller, "other", Account($"acct_{Guid.NewGuid():N}")));

        // Then
        Assert.All(answers, answer => Assert.Equal(HttpStatusCode.Created, answer.StatusCode));
        var brl = (await OrdersAsync(server, seller)).Where(x => x.Currency == "BRL").ToList();
        Assert.Equal([1, 2], brl.Select(x => x.Position));
        Assert.Equal(["fake", "other"], brl.Select(x => x.PaymentAccount.Company).Order());
    }

    [FunctionalFact]
    public async Task GivenTheSameCompanyConnectedTwiceAtOnce_WhenBothAreSaved_ThenOneIsAConflict()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server);

        // When
        var answers = await Task.WhenAll(
            ConnectAsync(server, seller, "fake", Account($"acct_{Guid.NewGuid():N}")),
            ConnectAsync(server, seller, "fake", Account($"acct_{Guid.NewGuid():N}")));

        // Then
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], answers.Select(x => x.StatusCode).Order());
        Assert.Equal(1, await QueryDatabaseAsync(server, context => context.PaymentAccounts.CountAsync(
            x => x.SellerId == seller.Id, Token)));
    }

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheyConnectAnAccount_ThenTheyAreRefused()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server, MemberRole.Admin);

        // When
        var answer = await ConnectAsync(server, seller, "fake", Account("acct_admin"));

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, answer.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenAMissingCredential_WhenTheOwnerConnects_ThenItIsNamed()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server);

        // When
        var answer = await ConnectAsync(server, seller, "fake", Account(""));

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Equal(["Account is required."], Errors(await JsonAsync(answer)));
    }

    [FunctionalFact]
    public async Task GivenTheCompanyRejectsOrCannotBeReached_WhenTheOwnerConnects_ThenNothingIsSaved()
    {
        // Given
        var server = FakeCompaniesServer();
        var seller = await SellerAsync(server);
        var rejected = $"acct_{Guid.NewGuid():N}";
        var unreachable = $"acct_{Guid.NewGuid():N}";
        Gateway(_fake, rejected).Script(GatewayOperations.CheckCredentials,
            GatewayResult<bool>.Declined("api_key_invalid"));
        Gateway(_fake, unreachable).Script(GatewayOperations.CheckCredentials,
            GatewayResult<bool>.Unavailable("timeout", outcomeUnknown: false));

        // When
        var refused = await ConnectAsync(server, seller, "fake", Account(rejected));
        var unavailable = await ConnectAsync(server, seller, "fake", Account(unreachable));

        // Then
        Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, unavailable.StatusCode);
        Assert.Equal(0, await QueryDatabaseAsync(server, context => context.PaymentAccounts.CountAsync(
            x => x.SellerId == seller.Id, Token)));
    }

    [FunctionalFact]
    public async Task GivenStripeLiveKeysOutsideProduction_WhenTheOwnerConnects_ThenTheyAreRefusedBeforeStripeIsCalled()
    {
        // Given: the real Stripe package, and a local server, which is not production.
        var server = StartServer();
        var seller = await SellerAsync(server);

        // When
        var answer = await ConnectAsync(server, seller, "stripe", new Dictionary<string, string?>
        {
            ["api_key"] = "sk_live_functional0000000000",
            ["publishable_key"] = "pk_live_functional0000000000",
            ["webhook_secret"] = "whsec_functional0000000000",
            ["currencies"] = "BRL,USD"
        });

        // Then
        Assert.Equal(HttpStatusCode.UnprocessableEntity, answer.StatusCode);
        Assert.Equal([PaymentAccountMessages.LiveCredentialsOutsideProduction], Errors(await JsonAsync(answer)));
    }

    [FunctionalFact]
    public async Task GivenAMalformedStripeKey_WhenTheOwnerConnects_ThenThePackagesMessageNamesTheField()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);

        // When
        var answer = await ConnectAsync(server, seller, "stripe", new Dictionary<string, string?>
        {
            ["api_key"] = "not-a-key",
            ["publishable_key"] = "pk_test_functional",
            ["webhook_secret"] = "whsec_functional",
            ["currencies"] = "BRL"
        });

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        Assert.Contains("api_key", Assert.Single(Errors(await JsonAsync(answer))));
    }

    [FunctionalFact]
    public async Task GivenTheRealServer_WhenTheCompaniesAreListed_ThenStripeAsksForItsFourCredentials()
    {
        // Given
        var server = StartServer();

        // When
        var answer = await server.Client.SendAsync(Request(HttpMethod.Get, "/api/payment-companies"), Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        var stripe = Assert.Single((await JsonAsync(answer)).GetProperty("data").GetProperty("companies").EnumerateArray());
        Assert.Equal("stripe", stripe.GetProperty("company").GetString());
        Assert.Equal(["api_key", "publishable_key", "webhook_secret", "currencies"],
            stripe.GetProperty("fields").EnumerateArray().Select(x => x.GetProperty("name").GetString()));
        Assert.Equal([true, false, true, false],
            stripe.GetProperty("fields").EnumerateArray().Select(x => x.GetProperty("secret").GetBoolean()));
    }

    /// <summary>Current version 1; reads values written "v9:" and refuses "v8:", as an older key that is gone.</summary>
    private sealed class OlderKeyProtector : ArturRios.Moneta.Shared.Secrets.ISecretProtector
    {
        public int CurrentVersion => 1;

        public string Protect(string secret) => $"v1:{secret}";

        public string Unprotect(string stored) => stored.StartsWith("v9:", StringComparison.Ordinal)
            ? stored[3..]
            : throw new ArturRios.Moneta.Shared.Secrets.SecretUnreadableException("its key is gone");

        public bool IsCurrent(string stored) => stored.StartsWith("v1:", StringComparison.Ordinal);
    }

    [FunctionalFact]
    public async Task GivenCredentialsUnderAnOlderKey_WhenSecretsAreRotated_ThenTheReadableOnesMoveToTheCurrentKey()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        var older = PaymentAccount.Connect(seller, "stripe", "v9:{}", 9, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, DateTimeOffset.UtcNow);
        var lost = PaymentAccount.Connect(seller, "other", "v8:{}", 8, new Dictionary<string, string>(),
            [PaymentMethodKind.Card], ["BRL"], _person, DateTimeOffset.UtcNow);
        await QueryDatabaseAsync(server, async context =>
        {
            context.Attach(seller);
            context.PaymentAccounts.AddRange(older, lost);
            return await context.SaveChangesAsync(Token);
        });

        try
        {
            // When
            var report = await QueryDatabaseAsync(server, context =>
                new ArturRios.Moneta.Infrastructure.Payments.PaymentAccountSecrets(context)
                    .RotateAsync(new OlderKeyProtector(), Token));

            // Then
            Assert.Equal(new ArturRios.Moneta.Shared.Secrets.SecretRotationReport(1, 1), report);
            var stored = await QueryDatabaseAsync(server, context => context.PaymentAccounts
                .Where(x => x.SellerId == seller.Id).OrderBy(x => x.Company).ToListAsync(Token));
            Assert.Equal([("other", "v8:{}", 8), ("stripe", "v1:{}", 1)],
                stored.Select(x => (x.Company, x.Credentials, x.KeyVersion)));
        }
        finally
        {
            // The functional tests share the database, and --rotate-secrets' own test expects nothing unreadable.
            await QueryDatabaseAsync(server, context => context.PaymentAccounts
                .Where(x => x.SellerId == seller.Id).ExecuteDeleteAsync(Token));
        }
    }
}
