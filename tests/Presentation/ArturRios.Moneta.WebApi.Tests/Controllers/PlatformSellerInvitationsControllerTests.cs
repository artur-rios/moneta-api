using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Infrastructure.Email;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Scheduling;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class PlatformSellerInvitationsControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private const string Path = "/api/platform/seller-invitations";
    private const string InvitationsRequest = "POST /api/scopes/" + FunctionalFixture.ScopeId + "/registration-invitations";

    private static string Unique() => $"seller-{Guid.NewGuid():N}@example.com";

    private void HeimdallInvites(string outcome = "Sent", int status = 200)
    {
        Fixture.Heimdall.Answer("POST /api/applications/token", 200, new
        {
            data = new { id = Guid.NewGuid(), token = "app-token", expiresAt = DateTimeOffset.UtcNow.AddMinutes(10) },
            messages = new[] { "Application token issued." },
            success = true
        });
        Fixture.Heimdall.Answer(InvitationsRequest, body => new FakeAnswer(status, new
        {
            data = new
            {
                results = new[]
                {
                    new { email = JsonDocument.Parse(body).RootElement.GetProperty("emails")[0].GetString(), outcome }
                }
            },
            messages = new[] { "Invitations processed." },
            success = status == 200
        }));
    }

    private HttpRequestMessage Request(HttpMethod method, string path, object? body = null, bool admin = true,
        string? token = null)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            token ?? Fixture.IssueToken(Guid.NewGuid(), platformAdmin: admin));

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<JsonElement>(Token));

    private static string[] Errors(JsonElement envelope) =>
        [.. envelope.GetProperty("errors").EnumerateArray().Select(error => error.GetString()!)];

    private async Task<JsonElement> InviteAsync(WebApiHost<Program> server, string email,
        HttpStatusCode expected = HttpStatusCode.Created)
    {
        var response = await server.Client.SendAsync(Request(HttpMethod.Post, Path, new { email }), Token);
        Assert.Equal(expected, response.StatusCode);

        return await JsonAsync(response);
    }

    [FunctionalTheory]
    [InlineData("GET", Path)]
    [InlineData("POST", Path)]
    [InlineData("DELETE", Path + "/7d1c8c35-2a3e-4b2f-9d7e-6a5b4c3d2e1f")]
    public async Task GivenNoToken_WhenCalled_ThenItIsRefusedAs401(string method, string path)
    {
        // Given
        var server = StartServer();

        // When
        var response = await server.Client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path), Token);

        // Then
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenAMembersToken_WhenTheInvitationsAreListed_ThenItIsForbidden()
    {
        // Given
        var server = StartServer();

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Get, Path, admin: false), Token);

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenAnotherScopesAdmin_WhenTheInvitationsAreListed_ThenItIsRefusedAs401()
    {
        // Given
        var server = StartServer();
        var foreign = Fixture.IssueToken(Guid.NewGuid(), platformAdmin: true, scopeId: Guid.NewGuid().ToString());

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Get, Path, token: foreign), Token);

        // Then
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenThePlatformAdmin_WhenAnAddressIsInvited_ThenHeimdallAndHermesAreCalledAndTheListShowsItOpenAndSent()
    {
        // Given
        HeimdallInvites();
        var server = StartServer();
        var email = Unique();

        // When
        var created = await InviteAsync(server, email);

        // Then
        Assert.Equal(SellerInvitationMessages.Created, created.GetProperty("messages")[0].GetString());
        Assert.Contains("POST /api/applications/token", Fixture.Heimdall.Requests);
        Assert.Contains(InvitationsRequest, Fixture.Heimdall.Requests);
        Assert.Contains("POST /api/emails", Fixture.Hermes.Requests);
        Assert.Contains(Fixture.Hermes.Bodies, body => body.Contains(email) &&
                                                     body.Contains("https://moneta.functional.test/invitations/"));

        var list = await JsonAsync(await server.Client.SendAsync(Request(HttpMethod.Get, $"{Path}?state=Open"), Token));
        var listed = list.GetProperty("data").EnumerateArray().Single(item => item.GetProperty("email").GetString() == email);
        Assert.Equal("Open", listed.GetProperty("state").GetString());
        Assert.Equal("Sent", listed.GetProperty("emailState").GetString());
        Assert.Equal("Sent", listed.GetProperty("heimdallResult").GetString());
        Assert.Equal(created.GetProperty("data").GetProperty("id").GetString(), listed.GetProperty("id").GetString());
    }

    [FunctionalFact]
    public async Task GivenABadAddress_WhenInvited_ThenItIsA400AndHeimdallIsNotCalled()
    {
        // Given
        var server = StartServer();

        // When
        var response = await InviteAsync(server, "not-an-address", HttpStatusCode.BadRequest);

        // Then
        Assert.Equal([SellerInvitationMessages.EmailInvalid], Errors(response));
        Assert.DoesNotContain(InvitationsRequest, Fixture.Heimdall.Requests);
    }

    [FunctionalFact]
    public async Task GivenAnOpenInvitation_WhenTheAddressIsInvitedAgain_ThenItIsA409()
    {
        // Given
        HeimdallInvites();
        var server = StartServer();
        var email = Unique();
        await InviteAsync(server, email);

        // When
        var response = await InviteAsync(server, email.ToUpperInvariant(), HttpStatusCode.Conflict);

        // Then
        Assert.Equal([SellerInvitationMessages.OpenInvitationExists], Errors(response));
    }

    [FunctionalFact]
    public async Task GivenTwoRequestsForOneAddressAtOnce_WhenInvited_ThenOnlyOneInvitationIsOpened()
    {
        // Given
        HeimdallInvites();
        var server = StartServer();
        var email = Unique();

        // When
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
            server.Client.SendAsync(Request(HttpMethod.Post, Path, new { email }), Token)));

        // Then
        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.All(responses.Where(response => response.StatusCode != HttpStatusCode.Created),
            response => Assert.Equal(HttpStatusCode.Conflict, response.StatusCode));
        Assert.Equal(1, await QueryDatabaseAsync(server, db => db.SellerInvitations.CountAsync(x => x.Email == email, Token)));
    }

    [FunctionalTheory]
    [InlineData(403, SellerInvitationMessages.HeimdallRefused)]
    [InlineData(409, SellerInvitationMessages.HeimdallRefused)]
    [InlineData(503, SellerInvitationMessages.HeimdallUnavailable)]
    public async Task GivenHeimdallNotSending_WhenInvited_ThenItIsA503AndNothingIsRecorded(int status, string message)
    {
        // Given
        HeimdallInvites(status: status);
        var server = StartServer();
        var email = Unique();

        // When
        var response = await InviteAsync(server, email, HttpStatusCode.ServiceUnavailable);

        // Then
        Assert.Equal([message], Errors(response));
        Assert.Equal(0, await QueryDatabaseAsync(server, db => db.SellerInvitations.CountAsync(x => x.Email == email, Token)));
        Assert.Empty(Fixture.Hermes.Requests);
    }

    [FunctionalFact]
    public async Task GivenAnAddressAlreadyRegistered_WhenInvited_ThenItIsRecordedAsSuch()
    {
        // Given
        HeimdallInvites("AlreadyRegistered");
        var server = StartServer();

        // When
        var created = await InviteAsync(server, Unique());

        // Then
        Assert.Equal("AlreadyRegistered", created.GetProperty("data").GetProperty("heimdallResult").GetString());
    }

    [FunctionalFact]
    public async Task GivenHermesDown_WhenInvited_ThenTheInvitationStandsAndItsEmailIsSentByTheJobLater()
    {
        // Given
        HeimdallInvites();
        Fixture.Hermes.Status = 503;
        var server = StartServer();
        var email = Unique();

        // When
        var created = await InviteAsync(server, email);

        // Then
        Assert.Equal("Pending", created.GetProperty("data").GetProperty("emailState").GetString());

        // Hermes is back, and the email's next attempt is due.
        Fixture.Hermes.Status = 200;
        Fixture.Hermes.Requests.Clear();
        await QueryDatabaseAsync(server, db => db.OutgoingEmails.Where(x => x.To == email)
            .ExecuteUpdateAsync(x => x.SetProperty(e => e.NextAttemptAt, DateTimeOffset.UtcNow.AddMinutes(-1)), Token));

        await using (var scope = server.Services.CreateAsyncScope())
        {
            var job = scope.ServiceProvider.GetServices<IScheduledJob>().OfType<SendQueuedEmailsJob>().Single();
            await job.RunAsync(Token);
        }

        Assert.Contains("POST /api/emails", Fixture.Hermes.Requests);
        var state = await QueryDatabaseAsync(server, db => db.OutgoingEmails.Where(x => x.To == email)
            .Select(x => new { x.State, x.ProtectedContent }).SingleAsync(Token));
        Assert.Equal(OutgoingEmailState.Sent, state.State);
        Assert.Equal(string.Empty, state.ProtectedContent);
    }

    [FunctionalFact]
    public async Task GivenAnEmailLeasedToItsSender_WhenTheJobRuns_ThenItIsNotSentTwice()
    {
        // Given
        HeimdallInvites();
        Fixture.Hermes.Status = 503;
        var server = StartServer();
        var email = Unique();
        await InviteAsync(server, email);
        Fixture.Hermes.Requests.Clear();

        // When
        await using (var scope = server.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetServices<IScheduledJob>().OfType<SendQueuedEmailsJob>().Single()
                .RunAsync(Token);
        }

        // Then: the failed attempt deferred it a minute, so nothing is due yet.
        Assert.Empty(Fixture.Hermes.Requests);
    }

    [FunctionalFact]
    public async Task GivenAnOpenInvitation_WhenRevokedTwice_ThenItIsRevokedThenA409()
    {
        // Given
        HeimdallInvites();
        var server = StartServer();
        var id = (await InviteAsync(server, Unique())).GetProperty("data").GetProperty("id").GetString();

        // When
        var first = await server.Client.SendAsync(Request(HttpMethod.Delete, $"{Path}/{id}"), Token);
        var second = await server.Client.SendAsync(Request(HttpMethod.Delete, $"{Path}/{id}"), Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal("Revoked", (await JsonAsync(first)).GetProperty("data").GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal([SellerInvitationMessages.AlreadyRevoked], Errors(await JsonAsync(second)));
    }

    [FunctionalFact]
    public async Task GivenNoSuchInvitation_WhenRevoked_ThenItIsA404()
    {
        // Given
        var server = StartServer();

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Delete, $"{Path}/{Guid.NewGuid()}"), Token);

        // Then
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenABadState_WhenListed_ThenItIsA400()
    {
        // Given
        var server = StartServer();

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Get, $"{Path}?state=Pending"), Token);

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([SellerInvitationMessages.InvalidState], Errors(await JsonAsync(response)));
    }
}
