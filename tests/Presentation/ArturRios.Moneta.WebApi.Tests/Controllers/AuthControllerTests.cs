using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class AuthControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private static object SignedIn(string token) => new
    {
        data = new { token, expiresAt = DateTimeOffset.UtcNow.AddHours(1), requiresTwoFactor = false, processingRestricted = false },
        messages = new[] { "Login successful." },
        success = true
    };

    private static readonly object s_refused = new { data = (object?)null, errors = new[] { "Invalid credentials." } };

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    [FunctionalFact]
    public async Task GivenAMembersCredentials_WhenSignedIn_ThenHeimdallsTokenIsReturned()
    {
        // Given
        var token = Fixture.IssueToken(Guid.NewGuid());
        Fixture.Heimdall.Answer("POST /api/auth/login", 200, SignedIn(token));
        var server = StartServer();

        // When
        var response = await server.Client.PostAsJsonAsync("/api/auth/sign-in",
            new { email = "ada@example.com", password = "secret" }, Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await JsonAsync(response)).GetProperty("data");
        Assert.Equal(token, data.GetProperty("token").GetString());
        Assert.Equal("Member", data.GetProperty("role").GetString());
        Assert.Contains(FunctionalFixture.ScopeId, Fixture.Heimdall.Bodies.First());
    }

    [FunctionalFact]
    public async Task GivenThePlatformAdminsCredentials_WhenSignedIn_ThenTheAdminSignInIsRelayedWithoutAScope()
    {
        // Given
        var token = Fixture.IssueToken(Guid.NewGuid(), platformAdmin: true);
        Fixture.Heimdall.Answer("POST /api/auth/login", body => body.Contains("scopeId")
            ? new FakeAnswer(401, s_refused)
            : new FakeAnswer(200, SignedIn(token)));
        var server = StartServer();

        // When
        var response = await server.Client.PostAsJsonAsync("/api/auth/sign-in",
            new { email = "root@example.com", password = "secret" }, Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("PlatformAdmin", (await JsonAsync(response)).GetProperty("data").GetProperty("role").GetString());
        Assert.Equal(2, Fixture.Heimdall.Requests.Count(request => request == "POST /api/auth/login"));
    }

    [FunctionalFact]
    public async Task GivenWrongCredentials_WhenSignedIn_ThenItIsA401()
    {
        // Given
        Fixture.Heimdall.Answer("POST /api/auth/login", 401, s_refused);
        var server = StartServer();

        // When
        var response = await server.Client.PostAsJsonAsync("/api/auth/sign-in",
            new { email = "ada@example.com", password = "wrong" }, Token);

        // Then
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(AuthMessages.InvalidCredentials, (await JsonAsync(response)).GetProperty("errors")[0].GetString());
    }

    [FunctionalFact]
    public async Task GivenAChallenge_WhenItIsAnswered_ThenTheTokenIsReturned()
    {
        // Given
        var token = Fixture.IssueToken(Guid.NewGuid());
        Fixture.Heimdall.Answer("POST /api/auth/2fa/verify", 200, SignedIn(token));
        var server = StartServer();

        // When
        var response = await server.Client.PostAsJsonAsync("/api/auth/two-factor/verify",
            new { challengeToken = "challenge", code = "123456" }, Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(token, (await JsonAsync(response)).GetProperty("data").GetProperty("token").GetString());
    }

    [FunctionalFact]
    public async Task GivenAChallenge_WhenItsCodeIsResent_ThenItIsRelayed()
    {
        // Given
        Fixture.Heimdall.Answer("POST /api/auth/2fa/challenge/resend", 200, new { success = true });
        var server = StartServer();

        // When
        var response = await server.Client.PostAsJsonAsync("/api/auth/two-factor/resend",
            new { challengeToken = "challenge" }, Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenGoogleOffForTheScope_WhenSignedInWithGoogle_ThenItIsA403()
    {
        // Given
        Fixture.Heimdall.Answer("POST /api/auth/google", 403, new { errors = new[] { "Google sign-in is unavailable." } });
        var server = StartServer();

        // When
        var response = await server.Client.PostAsJsonAsync("/api/auth/google", new { idToken = "id-token" }, Token);

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(AuthMessages.GoogleNotAvailable, (await JsonAsync(response)).GetProperty("errors")[0].GetString());
    }
}
