using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Infrastructure.Apps;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class IntegrationsControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    /// <summary>
    ///     An App API path no operation answers yet: an accepted key gets past authentication to a 404, a refused one
    ///     stops at a 401 (FR-AU-09).
    /// </summary>
    private const string AppApiProbe = "/api/v1/integration-key-probe";

    private readonly Guid _person = Guid.NewGuid();

    private async Task<Seller> SellerAsync(WebApiHost<Program> server, MemberRole role = MemberRole.Admin)
    {
        var now = DateTimeOffset.UtcNow;
        var seller = Seller.Create($"Shop {Guid.NewGuid():N}"[..24], "BR", now);
        Member.Create(seller, _person, "Ada", $"ada-{Guid.NewGuid():N}@example.com", role, now);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        await context.SaveChangesAsync(Token);

        return seller;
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

    private static async Task<HttpStatusCode> AppApiAsync(WebApiHost<Program> server, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, AppApiProbe);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);

        return (await server.Client.SendAsync(request, Token)).StatusCode;
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static string[] Errors(JsonElement envelope) =>
        [.. envelope.GetProperty("errors").EnumerateArray().Select(error => error.GetString()!)];

    private async Task<(Guid Id, string Secret)> KeyAsync(WebApiHost<Program> server, string integrations, Guid id)
    {
        var created = await SendAsync(server, HttpMethod.Post, $"{integrations}/{id}/api-keys");
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var data = (await JsonAsync(created)).GetProperty("data");

        return (data.GetProperty("key").GetProperty("id").GetGuid(), data.GetProperty("secret").GetString()!);
    }

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheyRotateAKeyAndDeleteTheIntegration_ThenTheAppApiFollowsEachStep()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        var integrations = $"/api/sellers/{seller.PublicId}/integrations";

        // When
        var created = await SendAsync(server, HttpMethod.Post, integrations, new { name = " Heimdall " });
        var id = (await JsonAsync(created)).GetProperty("data").GetProperty("integration").GetProperty("id").GetGuid();
        var (firstId, first) = await KeyAsync(server, integrations, id);
        var (_, second) = await KeyAsync(server, integrations, id);
        var bothWork = (await AppApiAsync(server, first), await AppApiAsync(server, second));
        var revoked = await SendAsync(server, HttpMethod.Delete, $"{integrations}/{id}/api-keys/{firstId}");
        var afterRevoke = (await AppApiAsync(server, first), await AppApiAsync(server, second));
        var listed = (await JsonAsync(await SendAsync(server, HttpMethod.Get, integrations))).GetProperty("data");
        var deleted = await SendAsync(server, HttpMethod.Delete, $"{integrations}/{id}");
        var afterDelete = await AppApiAsync(server, second);

        // Then
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), bothWork);
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.NotFound), afterRevoke);
        var integration = Assert.Single(listed.GetProperty("integrations").EnumerateArray());
        Assert.Equal("Heimdall", integration.GetProperty("name").GetString());
        var key = Assert.Single(integration.GetProperty("keys").EnumerateArray());
        Assert.Equal(second[..ApiKey.PrefixLength], key.GetProperty("prefix").GetString());
        Assert.NotEqual(JsonValueKind.Null, key.GetProperty("lastUsedAt").ValueKind);
        Assert.DoesNotContain(second, listed.GetRawText());
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, afterDelete);
        Assert.Empty((await JsonAsync(await SendAsync(server, HttpMethod.Get, integrations))).GetProperty("data")
            .GetProperty("integrations").EnumerateArray());
        Assert.Equal(5, await QueryDatabaseAsync(server, context => context.ChangeEntries.CountAsync(
            x => x.SellerId == seller.Id && x.RecordId == id && x.RecordKind == ChangeRecordKind.Integration, Token)));
    }

    [FunctionalFact]
    public async Task GivenANameInUse_WhenAnAdminCreatesItInAnotherCase_ThenItIsAConflict()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        var integrations = $"/api/sellers/{seller.PublicId}/integrations";
        await SendAsync(server, HttpMethod.Post, integrations, new { name = "Heimdall" });

        // When
        var response = await SendAsync(server, HttpMethod.Post, integrations, new { name = "HEIMDALL" });

        // Then
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal([IntegrationMessages.NameTaken], Errors(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenAViewer_WhenTheyListAndCreateIntegrations_ThenTheyListButCannotCreate()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, MemberRole.Viewer);
        var integrations = $"/api/sellers/{seller.PublicId}/integrations";

        // When
        var listed = await SendAsync(server, HttpMethod.Get, integrations);
        var created = await SendAsync(server, HttpMethod.Post, integrations, new { name = "Heimdall" });

        // Then
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, created.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenAnotherSellersIntegration_WhenAnAdminCreatesAKeyForIt_ThenItIsNotFound()
    {
        // Given
        var server = StartServer();
        var mine = await SellerAsync(server);
        var other = Seller.Create($"Other {Guid.NewGuid():N}"[..24], "BR", DateTimeOffset.UtcNow);
        var theirs = Integration.Create(other, "Theirs", Guid.NewGuid(), DateTimeOffset.UtcNow);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            context.Sellers.Add(other);
            context.Set<Integration>().Add(theirs);
            await context.SaveChangesAsync(Token);
        }

        // When
        var response = await SendAsync(server, HttpMethod.Post,
            $"/api/sellers/{mine.PublicId}/integrations/{theirs.PublicId}/api-keys");

        // Then
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal([IntegrationMessages.NotFound], Errors(await JsonAsync(response)));
    }

    private async Task<Guid> IntegrationAsync(WebApiHost<Program> server, string integrations)
    {
        var created = await SendAsync(server, HttpMethod.Post, integrations, new { name = "Shop" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        return (await JsonAsync(created)).GetProperty("data").GetProperty("integration").GetProperty("id").GetGuid();
    }

    private static Task<WebhookEndpoint?> StoredEndpointAsync(WebApiHost<Program> server, Guid integrationId) =>
        QueryDatabaseAsync(server, context => context.WebhookEndpoints
            .SingleOrDefaultAsync(x => x.Integration.PublicId == integrationId, Token));

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheySetChangeReplaceAndRemoveAnEndpoint_ThenEachStepIsKeptAndSecretsShownOnce()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        var integrations = $"/api/sellers/{seller.PublicId}/integrations";
        var id = await IntegrationAsync(server, integrations);
        var endpoint = $"{integrations}/{id}/webhook-endpoint";
        var protector = server.Services.GetRequiredService<ISecretProtector>();

        // When: set (steps 1 to 3)
        var set = await SendAsync(server, HttpMethod.Put, endpoint, new { url = "https://app.example.com/moneta" });

        // Then
        Assert.Equal(HttpStatusCode.Created, set.StatusCode);
        var first = (await JsonAsync(set)).GetProperty("data").GetProperty("secret").GetString()!;
        Assert.StartsWith(WebhookEndpoint.SecretStart, first);
        var stored = (await StoredEndpointAsync(server, id))!;
        Assert.NotEqual(first, stored.Secret);
        Assert.Equal(first, protector.Unprotect(stored.Secret));

        // When: change the address (AF-03)
        var changed = await SendAsync(server, HttpMethod.Put, endpoint, new { url = "https://new.example.com/hooks" });

        // Then
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(JsonValueKind.Null,
            (await JsonAsync(changed)).GetProperty("data").GetProperty("secret").ValueKind);
        Assert.Equal(first, protector.Unprotect((await StoredEndpointAsync(server, id))!.Secret));
        var listed = (await JsonAsync(await SendAsync(server, HttpMethod.Get, integrations)))
            .GetProperty("data").GetProperty("integrations")[0].GetProperty("webhookEndpoint");
        Assert.Equal("https://new.example.com/hooks", listed.GetProperty("url").GetString());
        Assert.False(listed.TryGetProperty("secret", out _));

        // When: replace the secret (step 4)
        var replaced = await SendAsync(server, HttpMethod.Post, $"{endpoint}/secret");

        // Then
        Assert.Equal(HttpStatusCode.OK, replaced.StatusCode);
        var second = (await JsonAsync(replaced)).GetProperty("data").GetProperty("secret").GetString()!;
        Assert.NotEqual(first, second);
        Assert.Equal(second, protector.Unprotect((await StoredEndpointAsync(server, id))!.Secret));

        // When: remove it (step 5)
        var removed = await SendAsync(server, HttpMethod.Delete, endpoint);

        // Then
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Null(await StoredEndpointAsync(server, id));
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(server, HttpMethod.Post, $"{endpoint}/secret")).StatusCode);
        var changes = await QueryDatabaseAsync(server, context => context.ChangeEntries
            .Where(x => x.RecordId == id).Select(x => x.After!).ToListAsync(Token));
        Assert.All(changes, after => Assert.DoesNotContain(first, after));
        Assert.All(changes, after => Assert.DoesNotContain(second, after));
    }

    [FunctionalFact]
    public async Task GivenAnHttpAddressOrAViewer_WhenTheEndpointIsSet_ThenItIsRefused()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        var integrations = $"/api/sellers/{seller.PublicId}/integrations";
        var id = await IntegrationAsync(server, integrations);
        var endpoint = $"{integrations}/{id}/webhook-endpoint";

        // When (AF-02)
        var plain = await SendAsync(server, HttpMethod.Put, endpoint, new { url = "http://app.example.com/moneta" });

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, plain.StatusCode);
        Assert.Equal([WebhookEndpointMessages.UrlInvalid], Errors(await JsonAsync(plain)));

        // When (AF-01)
        await QueryDatabaseAsync(server, context => context.Members
            .Where(x => x.SellerId == seller.Id)
            .ExecuteUpdateAsync(x => x.SetProperty(m => m.Role, MemberRole.Viewer), Token));
        var viewer = await SendAsync(server, HttpMethod.Put, endpoint, new { url = "https://app.example.com" });

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, viewer.StatusCode);
        Assert.Null(await StoredEndpointAsync(server, id));
    }

    [FunctionalFact]
    public async Task GivenAnIntegrationWithAnEndpoint_WhenItIsDeleted_ThenItsEndpointIsRemoved()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        var integrations = $"/api/sellers/{seller.PublicId}/integrations";
        var id = await IntegrationAsync(server, integrations);
        await SendAsync(server, HttpMethod.Put, $"{integrations}/{id}/webhook-endpoint",
            new { url = "https://app.example.com" });

        // When
        var deleted = await SendAsync(server, HttpMethod.Delete, $"{integrations}/{id}");

        // Then
        Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        Assert.Null(await StoredEndpointAsync(server, id));
    }

    /// <summary>Current version 1; reads values written "v9:" and refuses "v8:", as an older key that is gone.</summary>
    private sealed class OlderKeyProtector : ISecretProtector
    {
        public int CurrentVersion => 1;

        public string Protect(string secret) => $"v1:{secret}";

        public string Unprotect(string stored) => stored.StartsWith("v9:", StringComparison.Ordinal)
            ? stored[3..]
            : throw new SecretUnreadableException("its key is gone");

        public bool IsCurrent(string stored) => stored.StartsWith("v1:", StringComparison.Ordinal);
    }

    [FunctionalFact]
    public async Task GivenSigningSecretsUnderAnOlderKey_WhenSecretsAreRotated_ThenTheReadableOnesMoveToTheCurrentKey()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        var now = DateTimeOffset.UtcNow;
        var older = Integration.Create(seller, "Older", _person, now);
        older.SetEndpoint("https://older.example.com", "v9:whsec_a", 9, _person, now);
        var lost = Integration.Create(seller, "Lost", _person, now);
        lost.SetEndpoint("https://lost.example.com", "v8:whsec_b", 8, _person, now);
        await QueryDatabaseAsync(server, async context =>
        {
            context.Attach(seller);
            context.Integrations.AddRange(older, lost);
            return await context.SaveChangesAsync(Token);
        });

        try
        {
            // When
            var report = await QueryDatabaseAsync(server, context =>
                new WebhookEndpointSecrets(context).RotateAsync(new OlderKeyProtector(), Token));

            // Then
            Assert.Equal(new SecretRotationReport(1, 1), report);
            var stored = await QueryDatabaseAsync(server, context => context.WebhookEndpoints
                .Where(x => x.Integration.SellerId == seller.Id).OrderBy(x => x.Url)
                .Select(x => new { x.Url, x.Secret, x.KeyVersion }).ToListAsync(Token));
            Assert.Equal([("https://lost.example.com", "v8:whsec_b", 8), ("https://older.example.com", "v1:whsec_a", 1)],
                stored.Select(x => (x.Url, x.Secret, x.KeyVersion)));
        }
        finally
        {
            // The functional tests share the database, and --rotate-secrets' own test expects nothing unreadable.
            await QueryDatabaseAsync(server, context => context.WebhookEndpoints
                .Where(x => x.Integration.SellerId == seller.Id).ExecuteDeleteAsync(Token));
        }
    }
}
