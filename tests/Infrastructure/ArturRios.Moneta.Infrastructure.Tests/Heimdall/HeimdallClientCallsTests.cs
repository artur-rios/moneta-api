using System.Net;
using System.Text.Json;
using ArturRios.Moneta.Infrastructure.Heimdall;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Outbound;
using ArturRios.Util.Test.Attributes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;

namespace ArturRios.Moneta.Infrastructure.Tests.Heimdall;

public class HeimdallClientCallsTests
{
    private const string TokenPath = "/base/api/applications/token";
    private const string InvitationsPath = "/base/api/scopes/" + TestSettings.HeimdallScopeId + "/registration-invitations";

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly HeimdallApplicationTokens _tokens;
    private readonly StubHandler _handler = new();
    private readonly RecordingLogger<HeimdallClient> _logger = new();
    private int _tokensIssued;

    public HeimdallClientCallsTests() => _tokens = new HeimdallApplicationTokens(_clock);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private HeimdallClient Client() =>
        new(_handler.Client("http://heimdall.test/base/"), TestSettings.Read(TestSettings.Valid()).Heimdall,
            TestSettings.Read(TestSettings.Valid()).OutboundHttp, _tokens, _logger);

    private static HttpResponseMessage Json(HttpStatusCode status, object body) => new(status)
    {
        Content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json")
    };

    private static object Envelope(object? data, params string[] messages) =>
        new { data, messages, errors = Array.Empty<string>(), success = true };

    private HttpResponseMessage IssueToken(DateTimeOffset expiresAt) =>
        Json(HttpStatusCode.OK, Envelope(new { id = Guid.NewGuid(), token = $"app-token-{++_tokensIssued}", expiresAt }));

    /// <summary>Answers the token request with a token valid for ten minutes, and the invitation with <paramref name="invitation" />.</summary>
    private void Answer(Func<HttpResponseMessage> invitation) =>
        _handler.Respond = (request, _) => Task.FromResult(request.RequestUri!.AbsolutePath == TokenPath
            ? IssueToken(_clock.GetUtcNow().AddMinutes(10))
            : invitation());

    private static HttpResponseMessage Outcome(string outcome) => Json(HttpStatusCode.OK,
        Envelope(new { results = new[] { new { email = "ada@example.com", outcome } } }, "Invitations processed."));

    [UnitFact]
    public async Task GivenACredentialsSignIn_WhenSentInScope_ThenHeimdallsLoginIsCalledWithMonetasScope()
    {
        // Given
        _handler.Respond = (_, _) => Task.FromResult(Json(HttpStatusCode.OK, Envelope(new
        {
            token = "person-token",
            expiresAt = "2026-12-13T13:00:00Z",
            requiresTwoFactor = false,
            processingRestricted = false
        }, "Login successful.")));

        // When
        var result = await Client().SignInAsync("ada@example.com", "secret-password", true, Token);

        // Then
        Assert.True(result.IsSuccessStatus);
        Assert.Equal("person-token", result.Body!.Data!.Token);
        Assert.Equal("/base/api/auth/login", _handler.Requests[0].RequestUri!.AbsolutePath);
        using var body = JsonDocument.Parse(_handler.Bodies[0]);
        Assert.Equal("ada@example.com", body.RootElement.GetProperty("email").GetString());
        Assert.Equal("secret-password", body.RootElement.GetProperty("password").GetString());
        Assert.Equal(TestSettings.HeimdallScopeId, body.RootElement.GetProperty("scopeId").GetString());
    }

    [UnitFact]
    public async Task GivenAnAdminSignIn_WhenSentOutOfScope_ThenNoScopeIsSent()
    {
        // Given
        _handler.Respond = (_, _) => Task.FromResult(Json(HttpStatusCode.Unauthorized,
            new { data = (object?)null, messages = Array.Empty<string>(), errors = new[] { "Invalid credentials." } }));

        // When
        var result = await Client().SignInAsync("root@example.com", "secret-password", false, Token);

        // Then
        Assert.Equal(401, result.StatusCode);
        Assert.Equal(["Invalid credentials."], result.Body!.Errors!);
        using var body = JsonDocument.Parse(_handler.Bodies[0]);
        Assert.False(body.RootElement.TryGetProperty("scopeId", out _));
    }

    [UnitFact]
    public async Task GivenAChallenge_WhenVerified_ThenHeimdallsTwoFactorVerifyIsCalled()
    {
        // Given
        _handler.Respond = (_, _) => Task.FromResult(Json(HttpStatusCode.OK,
            Envelope(new { token = "person-token", expiresAt = "2026-12-13T13:00:00Z", processingRestricted = false })));

        // When
        var result = await Client().VerifyTwoFactorAsync("challenge", "123456", null, Token);

        // Then
        Assert.Equal("person-token", result.Body!.Data!.Token);
        Assert.Equal("/base/api/auth/2fa/verify", _handler.Requests[0].RequestUri!.AbsolutePath);
        using var body = JsonDocument.Parse(_handler.Bodies[0]);
        Assert.Equal("challenge", body.RootElement.GetProperty("challengeToken").GetString());
        Assert.Equal("123456", body.RootElement.GetProperty("code").GetString());
    }

    [UnitFact]
    public async Task GivenAChallenge_WhenItsCodeIsResent_ThenHeimdallsResendIsCalled()
    {
        // When
        var result = await Client().ResendTwoFactorCodeAsync("challenge", Token);

        // Then
        Assert.True(result.IsSuccessStatus);
        Assert.Equal("/base/api/auth/2fa/challenge/resend", _handler.Requests[0].RequestUri!.AbsolutePath);
        Assert.Contains("\"challengeToken\":\"challenge\"", _handler.Bodies[0]);
    }

    [UnitFact]
    public async Task GivenAPersonsToken_WhenTheirRecordIsRead_ThenHeimdallsPersonIsAskedForWithTheirToken()
    {
        // Given
        var id = Guid.NewGuid();
        _handler.Respond = (_, _) => Task.FromResult(Json(HttpStatusCode.OK,
            Envelope(new { id, name = "Ada", email = "ada@example.com", role = 3 })));

        // When
        var result = await Client().GetPersonAsync(id, "person-token", Token);

        // Then
        Assert.True(result.IsSuccessStatus);
        Assert.Equal("ada@example.com", result.Body!.Data!.Email);
        Assert.Equal("Ada", result.Body.Data.Name);
        Assert.Equal(HttpMethod.Get, _handler.Requests[0].Method);
        Assert.Equal($"/base/api/persons/{id}", _handler.Requests[0].RequestUri!.AbsolutePath);
        Assert.Equal("Bearer person-token", _handler.Requests[0].Headers.Authorization!.ToString());
    }

    [UnitFact]
    public async Task GivenAGoogleIdToken_WhenSignedIn_ThenHeimdallsGoogleSignInIsCalledInMonetasScope()
    {
        // When
        await Client().SignInWithGoogleAsync("google-id-token", "nonce-1", Token);

        // Then
        Assert.Equal("/base/api/auth/google", _handler.Requests[0].RequestUri!.AbsolutePath);
        using var body = JsonDocument.Parse(_handler.Bodies[0]);
        Assert.Equal("google-id-token", body.RootElement.GetProperty("idToken").GetString());
        Assert.Equal("nonce-1", body.RootElement.GetProperty("nonce").GetString());
        Assert.Equal(TestSettings.HeimdallScopeId, body.RootElement.GetProperty("scopeId").GetString());
    }

    [UnitFact]
    public async Task GivenAnInvitation_WhenRequested_ThenTheApplicationTokenIsIssuedAndSentAsBearer()
    {
        // Given
        Answer(() => Issued("ABCD-EFGH-JKLM-NPQR"));

        // When
        await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // Then
        Assert.Equal(TokenPath, _handler.Requests[0].RequestUri!.AbsolutePath);
        using (var token = JsonDocument.Parse(_handler.Bodies[0]))
        {
            Assert.Equal(TestSettings.HeimdallApplicationId, token.RootElement.GetProperty("applicationId").GetString());
            Assert.Equal(TestSettings.HeimdallScopeId, token.RootElement.GetProperty("scopeId").GetString());
            Assert.Equal(TestSettings.HeimdallApplicationSecret, token.RootElement.GetProperty("secret").GetString());
        }

        var invitation = _handler.Requests[1];
        Assert.Equal(InvitationsPath, invitation.RequestUri!.AbsolutePath);
        Assert.Equal("Bearer app-token-1", invitation.Headers.Authorization!.ToString());
        using var body = JsonDocument.Parse(_handler.Bodies[1]);
        Assert.Equal("ada@example.com", body.RootElement.GetProperty("emails")[0].GetString());
        Assert.Equal(3600, body.RootElement.GetProperty("lifetimeInSeconds").GetInt32());
    }

    [UnitFact]
    public async Task GivenATokenStillValid_WhenASecondCodeIsRequested_ThenTheTokenIsReused()
    {
        // Given
        Answer(() => Issued("ABCD-EFGH-JKLM-NPQR"));
        await Client().RequestInvitationCodeAsync("ada@example.com", Token);
        _clock.Advance(TimeSpan.FromMinutes(8));

        // When
        await Client().RequestInvitationCodeAsync("bob@example.com", Token);

        // Then
        Assert.Equal(1, _tokensIssued);
        Assert.Equal("Bearer app-token-1", _handler.Requests[2].Headers.Authorization!.ToString());
    }

    [UnitFact]
    public async Task GivenATokenAboutToExpire_WhenACodeIsRequested_ThenANewTokenIsIssued()
    {
        // Given
        Answer(() => Issued("ABCD-EFGH-JKLM-NPQR"));
        await Client().RequestInvitationCodeAsync("ada@example.com", Token);
        _clock.Advance(TimeSpan.FromMinutes(9.5));

        // When
        await Client().RequestInvitationCodeAsync("bob@example.com", Token);

        // Then
        Assert.Equal(2, _tokensIssued);
    }

    [UnitFact]
    public async Task GivenACachedTokenHeimdallNoLongerAccepts_WhenACodeIsRequested_ThenANewTokenIsIssuedAndItIsRetriedOnce()
    {
        // Given
        var answers = new Queue<HttpResponseMessage>([
            Issued("ABCD-EFGH-JKLM-NPQR"),
            Json(HttpStatusCode.Unauthorized, new { errors = new[] { "The application token was not accepted." } }),
            Outcome("AlreadyRegistered")
        ]);
        Answer(answers.Dequeue);
        await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // When
        var result = await Client().RequestInvitationCodeAsync("bob@example.com", Token);

        // Then
        Assert.Equal(new InvitationCodeResult(InvitationCodeOutcome.AlreadyRegistered, null), result);
        Assert.Equal(2, _tokensIssued);
        Assert.Equal("Bearer app-token-2", _handler.Requests[^1].Headers.Authorization!.ToString());
    }

    [UnitTheory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Conflict)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.PaymentRequired)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task GivenHeimdallRefusingTheInvitation_WhenRequested_ThenItIsRefused(HttpStatusCode status)
    {
        // Given
        Answer(() => Json(status, new { errors = new[] { "No." } }));

        // When
        var result = await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // Then
        Assert.Equal(new InvitationCodeResult(InvitationCodeOutcome.Refused, null), result);
    }

    [UnitTheory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.Found)]
    public async Task GivenHeimdallFailingTheInvitation_WhenRequested_ThenItIsUnavailable(HttpStatusCode status)
    {
        // Given
        Answer(() => new HttpResponseMessage(status));

        // When
        var result = await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // Then
        Assert.Equal(new InvitationCodeResult(InvitationCodeOutcome.Unavailable, null), result);
    }

    [UnitFact]
    public async Task GivenTheApplicationsCredentialsRefused_WhenACodeIsRequested_ThenItIsRefusedAndNotSent()
    {
        // Given
        _handler.Respond = (_, _) => Task.FromResult(Json(HttpStatusCode.Unauthorized,
            new { errors = new[] { "The application credentials were not accepted." } }));

        // When
        var result = await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // Then
        Assert.Equal(new InvitationCodeResult(InvitationCodeOutcome.Refused, null), result);
        Assert.Single(_handler.Requests);
    }

    [UnitFact]
    public async Task GivenHeimdallUnreachable_WhenACodeIsRequested_ThenItIsUnavailable()
    {
        // Given
        _handler.Respond = (_, _) => Task.FromException<HttpResponseMessage>(new HttpRequestException());

        // When
        var result = await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // Then
        Assert.Equal(new InvitationCodeResult(InvitationCodeOutcome.Unavailable, null), result);
    }

    [UnitFact]
    public async Task GivenAnAnswerWithNoResult_WhenACodeIsRequested_ThenItIsUnavailable()
    {
        // Given
        Answer(() => Json(HttpStatusCode.OK, Envelope(new { results = Array.Empty<object>() })));

        // When
        var result = await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // Then
        Assert.Equal(new InvitationCodeResult(InvitationCodeOutcome.Unavailable, null), result);
    }

    [UnitFact]
    public async Task GivenASentInvitationWithNoCode_WhenACodeIsRequested_ThenItIsUnavailableAndWarned()
    {
        // Given (a Heimdall older than caller delivery mails the code instead of answering it)
        Answer(() => Json(HttpStatusCode.OK,
            Envelope(new { results = new[] { new { email = "ada@example.com", outcome = "Sent" } } },
                "Invitations processed.")));

        // When
        var result = await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // Then
        Assert.Equal(new InvitationCodeResult(InvitationCodeOutcome.Unavailable, null), result);
        var warnings = _logger.Entries.Where(entry => entry.Level == LogLevel.Warning).Select(entry => entry.Message);
        Assert.Contains(warnings, message => message.Contains("without a code"));
        Assert.DoesNotContain("ada@example.com", _logger.All);
    }

    private static HttpResponseMessage Issued(string code) => Json(HttpStatusCode.OK,
        Envelope(new { results = new[] { new { email = "ada@example.com", outcome = "Sent", code } } },
            "Invitations processed."));

    [UnitFact]
    public async Task GivenHeimdallSendsACode_WhenRequestingOne_ThenTheRequestAsksCallerDeliveryForAnHour()
    {
        // Given
        Answer(() => Issued("ABCD-EFGH-JKLM-NPQR"));

        // When
        await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // Then
        var invitation = _handler.Requests.FindIndex(request => request.RequestUri!.AbsolutePath == InvitationsPath);
        using var body = JsonDocument.Parse(_handler.Bodies[invitation]);
        Assert.Equal("caller", body.RootElement.GetProperty("delivery").GetString());
        Assert.Equal(3600, body.RootElement.GetProperty("lifetimeInSeconds").GetInt32());
        Assert.Equal(["ada@example.com"],
            body.RootElement.GetProperty("emails").EnumerateArray().Select(email => email.GetString()));
        Assert.Equal("Bearer", _handler.Requests[invitation].Headers.Authorization!.Scheme);
    }

    [UnitFact]
    public async Task GivenHeimdallSendsACode_WhenRequestingOne_ThenTheResultIsIssuedWithTheCode()
    {
        // Given
        Answer(() => Issued("ABCD-EFGH-JKLM-NPQR"));

        // When
        var result = await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // Then
        Assert.Equal(new InvitationCodeResult(InvitationCodeOutcome.Issued, "ABCD-EFGH-JKLM-NPQR"), result);
    }

    [UnitTheory]
    [InlineData("AlreadyRegistered", InvitationCodeOutcome.AlreadyRegistered)]
    [InlineData("Invalid", InvitationCodeOutcome.InvalidAddress)]
    [InlineData("CoolingDown", InvitationCodeOutcome.Unavailable)]
    [InlineData("Sent", InvitationCodeOutcome.Unavailable)]
    public async Task GivenAnAnswerWithNoCode_WhenRequestingACode_ThenTheResultCarriesNoCode(string outcome,
        InvitationCodeOutcome expected)
    {
        // Given ("Sent" with no code: a Heimdall that ignored the delivery and mailed it)
        Answer(() => Outcome(outcome));

        // When
        var result = await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // Then
        Assert.Equal(new InvitationCodeResult(expected, null), result);
    }

    [UnitFact]
    public async Task GivenAnAlreadyRegisteredAddress_WhenRequestingACode_ThenTheResultIsAlreadyRegisteredWithNoCode()
    {
        // Given
        Answer(() => Outcome("AlreadyRegistered"));

        // When
        var result = await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // Then
        Assert.Equal(InvitationCodeOutcome.AlreadyRegistered, result.Outcome);
        Assert.Null(result.Code);
    }

    [UnitFact]
    public async Task GivenHeimdallAnswers401Twice_WhenRequestingACode_ThenTheResultIsRefused()
    {
        // Given
        Answer(() => Json(HttpStatusCode.Unauthorized, Envelope(null)));

        // When
        var result = await Client().RequestInvitationCodeAsync("ada@example.com", Token);

        // Then
        Assert.Equal(new InvitationCodeResult(InvitationCodeOutcome.Refused, null), result);
        Assert.Equal(2, _handler.Requests.Count(request => request.RequestUri!.AbsolutePath == InvitationsPath));
    }

    [UnitTheory]
    [InlineData(HttpStatusCode.Forbidden, true)]
    [InlineData(HttpStatusCode.PaymentRequired, true)]
    [InlineData(HttpStatusCode.TooManyRequests, true)]
    [InlineData(HttpStatusCode.BadRequest, false)]
    [InlineData(HttpStatusCode.Conflict, false)]
    [InlineData(HttpStatusCode.Created, false)]
    public async Task GivenHeimdallsAnswer_WhenRegistering_ThenOnlyARefusalBeyondTheFormIsLoggedAsAWarning(
        HttpStatusCode status, bool logged)
    {
        // Given
        _handler.Respond = (_, _) => Task.FromResult(Json(status, new { data = (object?)null, messages = Array.Empty<string>(), errors = new[] { "Some refusal." }, success = false }));

        // When
        await Client().RegisterAsync("ada@example.com", "Ada Lovelace", "a-long-password", "ABCD-EFGH-JKLM-NPQR",
            Token);

        // Then
        var warnings = _logger.Entries.Where(entry => entry.Level == LogLevel.Warning).Select(entry => entry.Message);
        if (logged)
        {
            Assert.Contains(warnings, message => message.Contains($"HTTP {(int)status}"));
        }
        else
        {
            Assert.Empty(warnings);
        }
    }

    [UnitFact]
    public async Task GivenACode_WhenRegistering_ThenTheBodyCarriesTheScopeNameEmailPasswordAndCode()
    {
        // Given
        _handler.Respond = (_, _) => Task.FromResult(Json(HttpStatusCode.Created, Envelope(new { id = Guid.NewGuid() })));

        // When
        var result = await Client().RegisterAsync("ada@example.com", "Ada Lovelace", "a-long-password",
            "ABCD-EFGH-JKLM-NPQR", Token);

        // Then
        Assert.Equal(201, result.StatusCode);
        Assert.Equal("/base/api/auth/register", _handler.Requests[0].RequestUri!.AbsolutePath);
        Assert.Null(_handler.Requests[0].Headers.Authorization);
        using var body = JsonDocument.Parse(_handler.Bodies[0]);
        Assert.Equal(TestSettings.HeimdallScopeId, body.RootElement.GetProperty("scopeId").GetString());
        Assert.Equal("Ada Lovelace", body.RootElement.GetProperty("name").GetString());
        Assert.Equal("ada@example.com", body.RootElement.GetProperty("email").GetString());
        Assert.Equal("a-long-password", body.RootElement.GetProperty("password").GetString());
        Assert.Equal("ABCD-EFGH-JKLM-NPQR", body.RootElement.GetProperty("invitationCode").GetString());
    }

    [UnitFact]
    public async Task GivenAnAddress_WhenRequestingRecovery_ThenTheBodyCarriesMonetasScope()
    {
        // Given
        _handler.Respond = (_, _) => Task.FromResult(Json(HttpStatusCode.Accepted, Envelope(null)));

        // When
        var result = await Client().RequestPasswordRecoveryAsync("ada@example.com", Token);

        // Then
        Assert.Equal(202, result.StatusCode);
        Assert.Equal("/base/api/auth/password-recovery", _handler.Requests[0].RequestUri!.AbsolutePath);
        using var body = JsonDocument.Parse(_handler.Bodies[0]);
        Assert.Equal("ada@example.com", body.RootElement.GetProperty("email").GetString());
        Assert.Equal(TestSettings.HeimdallScopeId, body.RootElement.GetProperty("scopeId").GetString());
    }

    [UnitFact]
    public async Task GivenAToken_WhenResetting_ThenTheBodyCarriesTokenAndNewPassword()
    {
        // Given
        _handler.Respond = (_, _) => Task.FromResult(Json(HttpStatusCode.OK, Envelope(null)));

        // When
        var result = await Client().ResetPasswordAsync("reset-token", "a-new-password", Token);

        // Then
        Assert.Equal(200, result.StatusCode);
        Assert.Equal("/base/api/auth/password-reset", _handler.Requests[0].RequestUri!.AbsolutePath);
        using var body = JsonDocument.Parse(_handler.Bodies[0]);
        Assert.Equal("reset-token", body.RootElement.GetProperty("token").GetString());
        // Heimdall's ResetPasswordCommand reads newPassword: a "password" key is ignored, and the reset is refused
        // with "Password is required.".
        Assert.Equal("a-new-password", body.RootElement.GetProperty("newPassword").GetString());
        Assert.False(body.RootElement.TryGetProperty("password", out _));
    }

    [UnitFact]
    public async Task GivenAnyCall_WhenItFails_ThenNoCodeOrPasswordIsLogged()
    {
        // Given Heimdall answering 400 to everything after a code, then unreachable
        Answer(() => Issued("ABCD-EFGH-JKLM-NPQR"));
        var client = Client();
        var code = (await client.RequestInvitationCodeAsync("ada@example.com", Token)).Code!;
        _handler.Respond = (_, _) => Task.FromResult(Json(HttpStatusCode.BadRequest,
            new { data = (object?)null, messages = Array.Empty<string>(), errors = new[] { "Refused." } }));

        // When
        await client.RegisterAsync("ada@example.com", "Ada", "a-long-password", code, Token);
        await client.ResetPasswordAsync("reset-token", "a-new-password", Token);
        _handler.Respond = (_, _) => throw new HttpRequestException("unreachable");
        await client.RegisterAsync("ada@example.com", "Ada", "a-long-password", code, Token);
        await client.ResetPasswordAsync("reset-token", "a-new-password", Token);

        // Then
        Assert.NotEmpty(_logger.Entries);
        Assert.DoesNotContain(code, _logger.All);
        Assert.DoesNotContain("a-long-password", _logger.All);
        Assert.DoesNotContain("a-new-password", _logger.All);
        Assert.DoesNotContain("reset-token", _logger.All);
    }

    [UnitFact]
    public void GivenTheClient_WhenItsScopeIsRead_ThenItIsMonetas() =>
        Assert.Equal(Guid.Parse(TestSettings.HeimdallScopeId), Client().ScopeId);
}
