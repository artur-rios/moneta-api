using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Infrastructure.Apps;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class DeliveriesControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();

    private async Task<(Seller Seller, Integration WithEndpoint, Integration Without)> SellerAsync(
        WebApiHost<Program> server, MemberRole role = MemberRole.Admin)
    {
        var now = DateTimeOffset.UtcNow;
        var seller = Seller.Create($"Shop {Guid.NewGuid():N}"[..24], "BR", now);
        Member.Create(seller, _person, "Ada", $"ada-{Guid.NewGuid():N}@example.com", role, now);
        var protector = server.Services.GetRequiredService<ISecretProtector>();
        var withEndpoint = Integration.Create(seller, "App", _person, now);
        withEndpoint.SetEndpoint($"https://{Guid.NewGuid():N}.example.com/hooks",
            protector.Protect(WebhookEndpoint.NewSecret()), protector.CurrentVersion, _person, now);
        var without = Integration.Create(seller, "Silent", _person, now);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        context.Integrations.AddRange(withEndpoint, without);
        await context.SaveChangesAsync(Token);

        return (seller, withEndpoint, without);
    }

    private static async Task<Event> RecordAsync(WebApiHost<Program> server, Seller seller)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var attached = await context.Sellers.SingleAsync(x => x.Id == seller.Id, Token);
        var recorded = await scope.ServiceProvider.GetRequiredService<IEventRecorder>()
            .RecordAsync(attached, EventTypes.CheckoutPaid, new { id = "c-1" }, Token);
        await context.SaveChangesAsync(Token);

        return recorded;
    }

    /// <summary>Runs the delivery job as the scheduler would, with endpoints answering through <paramref name="app" />.</summary>
    private static async Task DeliverAsync(WebApiHost<Program> server, RecordingApp app)
    {
        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var sender = new WebhookSender(new HttpClient(app), scope.ServiceProvider.GetRequiredService<ISecretProtector>(),
            TimeProvider.System, NullLogger<WebhookSender>.Instance);
        await new DeliverWebhooksJob(context, sender, TimeProvider.System).RunAsync(Token);
    }

    private Task<HttpResponseMessage> SendAsync(WebApiHost<Program> server, HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.IssueToken(_person));

        return server.Client.SendAsync(request, Token);
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Token)).GetProperty("data");

    [FunctionalFact]
    public async Task GivenAnEvent_WhenTwoInstancesDeliverItAndItIsResent_ThenEachDeliveryIsSentOnceWithTheSameId()
    {
        // Given
        var server = StartServer();
        var (seller, withEndpoint, without) = await SellerAsync(server);
        var recorded = await RecordAsync(server, seller);
        var app = new RecordingApp(withEndpoint.Endpoint!.Url);

        // When: two scheduler instances at once (AF-07)
        await Task.WhenAll(DeliverAsync(server, app), DeliverAsync(server, app));

        // Then: only the integration with an endpoint, once (steps 2 to 5, AF-03)
        var first = Assert.Single(app.Received);
        Assert.Equal(recorded.PublicId.ToString(), first.Id);
        var deliveries = $"/api/sellers/{seller.PublicId}/integrations/{withEndpoint.PublicId}/deliveries";
        var listed = (await DataAsync(await SendAsync(server, HttpMethod.Get, deliveries)))
            .GetProperty("deliveries")[0];
        Assert.Equal(("Delivered", 1, 200, EventTypes.CheckoutPaid),
            (listed.GetProperty("state").GetString(), listed.GetProperty("attempts").GetInt32(),
                listed.GetProperty("lastStatusCode").GetInt32(), listed.GetProperty("eventType").GetString()));
        Assert.Empty((await DataAsync(await SendAsync(server, HttpMethod.Get,
            $"/api/sellers/{seller.PublicId}/integrations/{without.PublicId}/deliveries"))).GetProperty("deliveries")
            .EnumerateArray());

        // When: resent (step 6)
        var resent = await SendAsync(server, HttpMethod.Post,
            $"/api/sellers/{seller.PublicId}/integrations/{withEndpoint.PublicId}/events/{recorded.PublicId}/resend");
        await DeliverAsync(server, app);

        // Then: the same identifier, a second time (AF-02)
        Assert.Equal(HttpStatusCode.Accepted, resent.StatusCode);
        Assert.Equal([recorded.PublicId.ToString(), recorded.PublicId.ToString()], app.Received.Select(x => x.Id));
        Assert.Equal(2, (await DataAsync(await SendAsync(server, HttpMethod.Get, deliveries)))
            .GetProperty("deliveries").GetArrayLength());
    }

    [FunctionalFact]
    public async Task GivenAnEndpointThatFails_WhenTheJobRuns_ThenTheDeliveryWaitsForItsRetry()
    {
        // Given
        var server = StartServer();
        var (seller, withEndpoint, _) = await SellerAsync(server);
        await RecordAsync(server, seller);
        var app = new RecordingApp(withEndpoint.Endpoint!.Url, HttpStatusCode.ServiceUnavailable);

        // When (AF-01)
        await DeliverAsync(server, app);
        await DeliverAsync(server, app);

        // Then: tried once, and not again before its retry is due
        Assert.Single(app.Received);
        var stored = await QueryDatabaseAsync(server, context => context.WebhookDeliveries
            .SingleAsync(x => x.IntegrationId == withEndpoint.Id, Token));
        Assert.Equal((WebhookDeliveryState.Pending, 1, 503), (stored.State, stored.Attempts, stored.LastStatusCode));
        Assert.True(stored.NextAttemptAt > DateTimeOffset.UtcNow);
    }

    [FunctionalFact]
    public async Task GivenAViewer_WhenTheyListAndResend_ThenTheyListButCannotResend()
    {
        // Given
        var server = StartServer();
        var (seller, withEndpoint, _) = await SellerAsync(server, MemberRole.Viewer);
        var recorded = await RecordAsync(server, seller);
        var integration = $"/api/sellers/{seller.PublicId}/integrations/{withEndpoint.PublicId}";

        // When
        var listed = await SendAsync(server, HttpMethod.Get, $"{integration}/deliveries");
        var resent = await SendAsync(server, HttpMethod.Post, $"{integration}/events/{recorded.PublicId}/resend");
        var unknown = await SendAsync(server, HttpMethod.Get,
            $"/api/sellers/{seller.PublicId}/integrations/{Guid.NewGuid()}/deliveries");

        // Then
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, resent.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    /// <summary>An app's endpoint: answers <paramref name="status" /> at <paramref name="url" />, and keeps what it got.</summary>
    private sealed class RecordingApp(string url, HttpStatusCode status = HttpStatusCode.OK) : HttpMessageHandler
    {
        public ConcurrentQueue<(string Id, string Body)> Queue { get; } = new();

        public IReadOnlyList<(string Id, string Body)> Received => [.. Queue];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (request.RequestUri!.ToString() == url)
            {
                Queue.Enqueue((request.Headers.GetValues("webhook-id").Single(),
                    await request.Content!.ReadAsStringAsync(cancellationToken)));
            }

            return new HttpResponseMessage(request.RequestUri!.ToString() == url ? status : HttpStatusCode.NotFound);
        }
    }
}
