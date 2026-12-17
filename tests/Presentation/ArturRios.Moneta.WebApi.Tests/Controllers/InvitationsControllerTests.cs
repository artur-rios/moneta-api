using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Tests.Support;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Functional;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace ArturRios.Moneta.WebApi.Tests.Controllers;

public class InvitationsControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}";

    private static async Task<string> InviteAsync(WebApiHost<Program> server, string email,
        Action<SellerInvitation>? change = null, DateTimeOffset? createdAt = null)
    {
        var token = InvitationTokens.New();
        var invitation = SellerInvitation.Create(email, InvitationTokens.Hash(token), HeimdallInvitationResult.Sent,
            Guid.NewGuid(), createdAt ?? DateTimeOffset.UtcNow.AddMinutes(-1));
        change?.Invoke(invitation);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.SellerInvitations.Add(invitation);
        await context.SaveChangesAsync(Token);

        return token;
    }

    private void HeimdallKnows(Guid identity, string email, string name = "Ada Lovelace", int status = 200) =>
        Fixture.Heimdall.AnswerAlways($"GET /api/persons/{identity}", _ => new FakeAnswer(status, new
        {
            data = new { id = identity, name, email, role = 3 },
            messages = new[] { "Person retrieved." },
            success = status == 200
        }));

    private static HttpRequestMessage Request(HttpMethod method, string path, string? token, object? body = null)
    {
        var request = new HttpRequestMessage(method, path);

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static string[] Errors(JsonElement envelope) =>
        [.. envelope.GetProperty("errors").EnumerateArray().Select(error => error.GetString()!)];

    private static Task<HttpResponseMessage> AcceptAsync(WebApiHost<Program> server, string invitation, string? token,
        object? body = null) =>
        server.Client.SendAsync(Request(HttpMethod.Post, $"/api/invitations/{invitation}/accept", token,
            body ?? new { name = "Ada's Shop", country = "BR" }), Token);

    private static async Task<InvitationState> StateAsync(WebApiHost<Program> server, string email)
    {
        await using var scope = server.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().SellerInvitations
            .Where(x => x.Email == email).Select(x => x.State).SingleAsync(Token);
    }

    [FunctionalFact]
    public async Task GivenAnOpenInvitationsLink_WhenReadWithoutSigningIn_ThenItSaysItInvitesToCreateASeller()
    {
        // Given
        using var server = StartServer();
        var email = $"{Unique("read")}@example.com";
        var token = await InviteAsync(server, email);

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Get, $"/api/invitations/{token}", null), Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await JsonAsync(response)).GetProperty("data");
        Assert.Equal("Seller", data.GetProperty("kind").GetString());
        Assert.Equal(email, data.GetProperty("email").GetString());
    }

    [FunctionalFact]
    public async Task GivenALinkNoInvitationHas_WhenRead_ThenItIsNotFound()
    {
        // Given
        using var server = StartServer();

        // When
        var response = await server.Client.SendAsync(
            Request(HttpMethod.Get, $"/api/invitations/{InvitationTokens.New()}", null), Token);

        // Then
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal([InvitationMessages.NotFound], Errors(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenARevokedInvitationsLink_WhenRead_ThenItSaysItWasRevoked()
    {
        // Given
        using var server = StartServer();
        var token = await InviteAsync(server, $"{Unique("revoked")}@example.com",
            invitation => invitation.Revoke(DateTimeOffset.UtcNow));

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Get, $"/api/invitations/{token}", null), Token);

        // Then
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal([SellerInvitationMessages.AlreadyRevoked], Errors(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenTheInvitee_WhenTheyAccept_ThenTheSellerIsCreatedWithThemAsOwnerAndListedAsTheirs()
    {
        // Given
        using var server = StartServer();
        var email = $"{Unique("owner")}@example.com";
        var invitation = await InviteAsync(server, email);
        var identity = Guid.NewGuid();
        HeimdallKnows(identity, email.ToUpperInvariant());
        var person = Fixture.IssueToken(identity);
        var name = Unique("Shop");

        // When
        var accepted = await AcceptAsync(server, invitation, person, new { name = $" {name} ", country = "br" });
        var listed = await server.Client.SendAsync(Request(HttpMethod.Get, "/api/me/sellers", person), Token);

        // Then
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        var seller = (await JsonAsync(accepted)).GetProperty("data");
        Assert.Equal(name, seller.GetProperty("name").GetString());
        Assert.Equal("BR", seller.GetProperty("country").GetString());
        Assert.Equal("Owner", seller.GetProperty("role").GetString());
        Assert.Equal("Active", seller.GetProperty("state").GetString());
        Assert.Equal(InvitationState.Accepted, await StateAsync(server, email));
        Assert.Contains($"GET /api/persons/{identity}", Fixture.Heimdall.Requests);

        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        var mine = Assert.Single((await JsonAsync(listed)).GetProperty("data").GetProperty("sellers").EnumerateArray());
        Assert.Equal(seller.GetProperty("sellerId").GetString(), mine.GetProperty("sellerId").GetString());
        Assert.Equal("Owner", mine.GetProperty("role").GetString());

        await using var scope = server.Services.CreateAsyncScope();
        var member = await scope.ServiceProvider.GetRequiredService<AppDbContext>().Members
            .SingleAsync(x => x.HeimdallIdentityId == identity, Token);
        Assert.Equal(email, member.Email);
        Assert.Equal("Ada Lovelace", member.Name);
    }

    [FunctionalFact]
    public async Task GivenTheInviteeSubmittingTwiceAtOnce_WhenBothArrive_ThenOneSellerExistsAndTheOtherIsRefusedAsUsed()
    {
        // Given
        using var server = StartServer();
        var email = $"{Unique("twice")}@example.com";
        var invitation = await InviteAsync(server, email);
        var identity = Guid.NewGuid();
        HeimdallKnows(identity, email);
        var person = Fixture.IssueToken(identity);
        var name = Unique("Twice");

        // When
        var responses = await Task.WhenAll(
            AcceptAsync(server, invitation, person, new { name, country = "US" }),
            AcceptAsync(server, invitation, person, new { name, country = "US" }));

        // Then
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict],
            responses.Select(response => response.StatusCode).Order());
        var refused = responses.Single(response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal([SellerInvitationMessages.AlreadyAccepted], Errors(await JsonAsync(refused)));
        await using var scope = server.Services.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<AppDbContext>().Sellers
            .CountAsync(x => x.Name == name, Token));
    }

    [FunctionalFact]
    public async Task GivenSomeoneSignedInWithAnotherAddress_WhenTheyAccept_ThenItIsRefusedAndTheInvitationStaysOpen()
    {
        // Given
        using var server = StartServer();
        var email = $"{Unique("invitee")}@example.com";
        var invitation = await InviteAsync(server, email);
        var identity = Guid.NewGuid();
        HeimdallKnows(identity, "someone.else@example.com");

        // When
        var response = await AcceptAsync(server, invitation, Fixture.IssueToken(identity));

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal([InvitationMessages.OtherAddress], Errors(await JsonAsync(response)));
        Assert.Equal(InvitationState.Open, await StateAsync(server, email));
    }

    [FunctionalFact]
    public async Task GivenHeimdallUnavailable_WhenTheInviteeAccepts_ThenItIsUnavailableAndTheInvitationStaysOpen()
    {
        // Given
        using var server = StartServer();
        var email = $"{Unique("down")}@example.com";
        var invitation = await InviteAsync(server, email);
        var identity = Guid.NewGuid();
        HeimdallKnows(identity, email, status: 503);

        // When
        var response = await AcceptAsync(server, invitation, Fixture.IssueToken(identity));

        // Then
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(InvitationState.Open, await StateAsync(server, email));
    }

    [FunctionalFact]
    public async Task GivenAMissingNameAndAnUnknownCountry_WhenAccepted_ThenBothAreSaidAndNothingIsCreated()
    {
        // Given
        using var server = StartServer();
        var email = $"{Unique("form")}@example.com";
        var invitation = await InviteAsync(server, email);
        var identity = Guid.NewGuid();
        HeimdallKnows(identity, email);

        // When
        var response = await AcceptAsync(server, invitation, Fixture.IssueToken(identity), new { name = "", country = "XX" });

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([InvitationMessages.NameRequired, InvitationMessages.CountryUnknown],
            Errors(await JsonAsync(response)));
        Assert.Equal(InvitationState.Open, await StateAsync(server, email));
    }

    [FunctionalFact]
    public async Task GivenAnExpiredInvitation_WhenAccepted_ThenItSaysItExpired()
    {
        // Given
        using var server = StartServer();
        var email = $"{Unique("expired")}@example.com";
        var invitation = await InviteAsync(server, email, createdAt: DateTimeOffset.UtcNow.AddDays(-8));
        var identity = Guid.NewGuid();
        HeimdallKnows(identity, email);

        // When
        var response = await AcceptAsync(server, invitation, Fixture.IssueToken(identity));

        // Then
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal([SellerInvitationMessages.AlreadyExpired], Errors(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenThePlatformAdminInvitedThemselves_WhenTheyAccept_ThenTheyOwnTheSellerToo()
    {
        // Given
        using var server = StartServer();
        var email = $"{Unique("admin")}@example.com";
        var invitation = await InviteAsync(server, email);
        var identity = Guid.NewGuid();
        HeimdallKnows(identity, email);

        // When
        var response = await AcceptAsync(server, invitation, Fixture.IssueToken(identity, platformAdmin: true));

        // Then
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenNobodySignedIn_WhenAnInvitationIsAcceptedOrSellersListed_ThenSignInIsRequired()
    {
        // Given
        using var server = StartServer();
        var invitation = await InviteAsync(server, $"{Unique("anonymous")}@example.com");

        // When
        var accepted = await AcceptAsync(server, invitation, null);
        var listed = await server.Client.SendAsync(Request(HttpMethod.Get, "/api/me/sellers", null), Token);

        // Then
        Assert.Equal(HttpStatusCode.Unauthorized, accepted.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, listed.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenAPersonInNoSeller_WhenTheirSellersAreListed_ThenTheListIsEmpty()
    {
        // Given
        using var server = StartServer();

        // When
        var response = await server.Client.SendAsync(
            Request(HttpMethod.Get, "/api/me/sellers", Fixture.IssueToken(Guid.NewGuid())), Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty((await JsonAsync(response)).GetProperty("data").GetProperty("sellers").EnumerateArray());
    }

    private static async Task<(string Token, Seller Seller)> InviteMemberAsync(WebApiHost<Program> server,
        string email, MemberRole role, SellerState state = SellerState.Active)
    {
        var token = InvitationTokens.New();
        var seller = Seller.Create(Unique("Team")[..20], "BR", DateTimeOffset.UtcNow.AddDays(-1));
        seller.State = state;
        Member.Create(seller, Guid.NewGuid(), "Olga", $"{Unique("olga")}@example.com", MemberRole.Owner,
            seller.CreatedAt);
        var invitation = MemberInvitation.Create(seller, email, role, InvitationTokens.Hash(token),
            HeimdallInvitationResult.Sent, Guid.NewGuid(), DateTimeOffset.UtcNow.AddMinutes(-1));

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        context.MemberInvitations.Add(invitation);
        await context.SaveChangesAsync(Token);

        return (token, seller);
    }

    [FunctionalFact]
    public async Task GivenAMemberInvitationsLink_WhenRead_ThenItNamesTheSellerAndTheRole()
    {
        // Given
        using var server = StartServer();
        var email = $"{Unique("join-read")}@example.com";
        var (token, seller) = await InviteMemberAsync(server, email, MemberRole.Viewer);

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Get, $"/api/invitations/{token}", null), Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await JsonAsync(response)).GetProperty("data");
        Assert.Equal("Member", data.GetProperty("kind").GetString());
        Assert.Equal(email, data.GetProperty("email").GetString());
        Assert.Equal(seller.Name, data.GetProperty("sellerName").GetString());
        Assert.Equal("Viewer", data.GetProperty("role").GetString());
    }

    [FunctionalFact]
    public async Task GivenTheInvitee_WhenTheyAcceptAMemberInvitation_ThenTheyJoinInItsRoleAndSeeItListed()
    {
        // Given
        using var server = StartServer();
        var email = $"{Unique("joiner")}@example.com";
        var (invitation, seller) = await InviteMemberAsync(server, email, MemberRole.Admin);
        var identity = Guid.NewGuid();
        HeimdallKnows(identity, email);
        var person = Fixture.IssueToken(identity);

        // When
        var accepted = await AcceptAsync(server, invitation, person, new { });
        var listed = await server.Client.SendAsync(Request(HttpMethod.Get, "/api/me/sellers", person), Token);

        // Then
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
        var joined = (await JsonAsync(accepted)).GetProperty("data");
        Assert.Equal(seller.PublicId.ToString(), joined.GetProperty("sellerId").GetString());
        Assert.Equal("Admin", joined.GetProperty("role").GetString());
        var mine = Assert.Single((await JsonAsync(listed)).GetProperty("data").GetProperty("sellers").EnumerateArray());
        Assert.Equal(seller.PublicId.ToString(), mine.GetProperty("sellerId").GetString());
        Assert.Equal("Admin", mine.GetProperty("role").GetString());

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.Equal(InvitationState.Accepted, await context.MemberInvitations
            .Where(x => x.Email == email).Select(x => x.State).SingleAsync(Token));
        Assert.Equal(2, await context.Members.CountAsync(x => x.Seller.PublicId == seller.PublicId, Token));
    }

    [FunctionalFact]
    public async Task GivenTheInviteeAcceptingTwiceAtOnce_WhenBothArrive_ThenOneMembershipExistsAndTheOtherIsRefused()
    {
        // Given
        using var server = StartServer();
        var email = $"{Unique("join-twice")}@example.com";
        var (invitation, _) = await InviteMemberAsync(server, email, MemberRole.Viewer, SellerState.Suspended);
        var identity = Guid.NewGuid();
        HeimdallKnows(identity, email);
        var person = Fixture.IssueToken(identity);

        // When
        var responses = await Task.WhenAll(AcceptAsync(server, invitation, person, new { }),
            AcceptAsync(server, invitation, person, new { }));

        // Then
        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict],
            responses.Select(response => response.StatusCode).Order());
        var refused = responses.Single(response => response.StatusCode == HttpStatusCode.Conflict);
        Assert.Equal([MemberInvitationMessages.AlreadyAccepted], Errors(await JsonAsync(refused)));
        await using var scope = server.Services.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<AppDbContext>().Members
            .CountAsync(x => x.HeimdallIdentityId == identity, Token));
    }

    [FunctionalFact]
    public async Task GivenSomeoneSignedInWithAnotherAddress_WhenTheyAcceptAMemberInvitation_ThenItIsForbidden()
    {
        // Given
        using var server = StartServer();
        var (invitation, _) = await InviteMemberAsync(server, $"{Unique("join-other")}@example.com", MemberRole.Admin);
        var identity = Guid.NewGuid();
        HeimdallKnows(identity, "someone-else@example.com");

        // When
        var response = await AcceptAsync(server, invitation, Fixture.IssueToken(identity), new { });

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal([InvitationMessages.OtherAddress], Errors(await JsonAsync(response)));
    }

    private void HeimdallRegisters(string personToken)
    {
        Fixture.Heimdall.Answer("POST /api/applications/token", 200, new
        {
            data = new { id = Guid.NewGuid(), token = "app-token", expiresAt = DateTimeOffset.UtcNow.AddMinutes(10) },
            messages = new[] { "Application token issued." },
            success = true
        });
        Fixture.Heimdall.Answer($"POST /api/scopes/{FunctionalFixture.ScopeId}/registration-invitations", body =>
            new FakeAnswer(200, new
            {
                data = new
                {
                    results = new[]
                    {
                        new
                        {
                            email = JsonDocument.Parse(body).RootElement.GetProperty("emails")[0].GetString(),
                            outcome = "Sent",
                            code = "ABCD-EFGH-JKLM-NPQR"
                        }
                    }
                },
                messages = new[] { "Invitations processed." },
                success = true
            }));
        Fixture.Heimdall.Answer("POST /api/auth/register", 201, new
        {
            data = new { personId = Guid.NewGuid() },
            messages = new[] { "Your account is ready. You can sign in now." },
            success = true
        });
        Fixture.Heimdall.Answer("POST /api/auth/login", 200, new
        {
            data = new
            {
                token = personToken,
                expiresAt = DateTimeOffset.UtcNow.AddHours(1),
                requiresTwoFactor = false,
                processingRestricted = false
            },
            messages = new[] { "Login successful." },
            success = true
        });
    }

    [FunctionalFact]
    public async Task GivenAnOpenInvitation_WhenPostingTheAccount_ThenAnswers200WithAToken()
    {
        // Given
        var personToken = Fixture.IssueToken(Guid.NewGuid());
        HeimdallRegisters(personToken);
        using var server = StartServer();
        var email = $"{Unique("account")}@example.com";
        var invitation = await InviteAsync(server, email);

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Post, $"/api/invitations/{invitation}/account",
            null, new { name = "Ada Lovelace", password = "a-long-password" }), Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var envelope = await JsonAsync(response);
        Assert.Equal(personToken, envelope.GetProperty("data").GetProperty("token").GetString());
        Assert.Equal(AuthMessages.SignedIn, envelope.GetProperty("messages")[0].GetString());
        var register = Fixture.Heimdall.Bodies.Single(body => body.Contains("invitationCode"));
        Assert.Contains(email, register);
        Assert.Contains("ABCD-EFGH-JKLM-NPQR", register);
        Assert.Equal(InvitationState.Open, await StateAsync(server, email));
    }

    [FunctionalFact]
    public async Task GivenNoBearer_WhenPostingTheAccount_ThenItIsNotRefusedAs401()
    {
        // Given
        using var server = StartServer();

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Post,
            $"/api/invitations/{InvitationTokens.New()}/account", null,
            new { name = "Ada Lovelace", password = "a-long-password" }), Token);

        // Then
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal([InvitationMessages.NotFound], Errors(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenOneInvitationTriedFiveTimes_WhenPostingTheAccountAgain_ThenAnswers429WithRetryAfter()
    {
        // Given: every attempt asks Heimdall for a code, so one link's attempts have their own budget (IR-10).
        HeimdallRegisters(Fixture.IssueToken(Guid.NewGuid()));
        Fixture.Heimdall.Answer("POST /api/auth/register", 400, new
        {
            data = (object?)null,
            errors = new[] { "Password must be at least 8 characters." }
        });
        using var server = StartServer();
        var invitation = await InviteAsync(server, $"{Unique("retries")}@example.com");

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await server.Client.SendAsync(Request(HttpMethod.Post,
                $"/api/invitations/{invitation}/account", null, new { name = "Ada Lovelace", password = "short" }),
                Token)).StatusCode);
        }

        // When
        var refused = await server.Client.SendAsync(Request(HttpMethod.Post,
            $"/api/invitations/{invitation}/account", null, new { name = "Ada Lovelace", password = "short" }), Token);

        // Then
        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Equal("300", refused.Headers.GetValues("Retry-After").Single());
        Assert.Equal([InvitationAccountMessages.TooManyAttempts], Errors(await JsonAsync(refused)));
    }

    [FunctionalFact]
    public async Task GivenAnAddressWithAnAccount_WhenPostingTheAccount_ThenAnswers409SignInInstead()
    {
        // Given
        HeimdallRegisters(Fixture.IssueToken(Guid.NewGuid()));
        Fixture.Heimdall.Answer("POST /api/auth/register", 409, new
        {
            data = (object?)null,
            errors = new[] { "This address already has an account. Sign in instead." }
        });
        using var server = StartServer();
        var invitation = await InviteAsync(server, $"{Unique("taken")}@example.com");

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Post, $"/api/invitations/{invitation}/account",
            null, new { name = "Ada Lovelace", password = "a-long-password" }), Token);

        // Then
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal([InvitationAccountMessages.AlreadyHasAccount], Errors(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenAPasswordHeimdallRefuses_WhenPostingTheAccount_ThenAnswers400WithItsMessage()
    {
        // Given
        HeimdallRegisters(Fixture.IssueToken(Guid.NewGuid()));
        Fixture.Heimdall.Answer("POST /api/auth/register", 400, new
        {
            data = (object?)null,
            errors = new[] { "Password must be at least 12 characters long." }
        });
        using var server = StartServer();
        var invitation = await InviteAsync(server, $"{Unique("weak")}@example.com");

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Post, $"/api/invitations/{invitation}/account",
            null, new { name = "Ada Lovelace", password = "short" }), Token);

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(["Password must be at least 12 characters long."], Errors(await JsonAsync(response)));
    }
}
