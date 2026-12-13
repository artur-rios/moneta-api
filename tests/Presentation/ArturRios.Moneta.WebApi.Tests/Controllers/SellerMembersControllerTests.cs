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

public class SellerMembersControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private const string InvitationsRequest =
        "POST /api/scopes/" + FunctionalFixture.ScopeId + "/registration-invitations";

    private readonly Guid _owner = Guid.NewGuid();

    private static string Unique() => $"member-{Guid.NewGuid():N}@example.com";

    private void HeimdallInvites()
    {
        Fixture.Heimdall.Answer("POST /api/applications/token", 200, new
        {
            data = new { id = Guid.NewGuid(), token = "app-token", expiresAt = DateTimeOffset.UtcNow.AddMinutes(10) },
            messages = new[] { "Application token issued." },
            success = true
        });
        Fixture.Heimdall.Answer(InvitationsRequest, body => new FakeAnswer(200, new
        {
            data = new
            {
                results = new[]
                {
                    new
                    {
                        email = JsonDocument.Parse(body).RootElement.GetProperty("emails")[0].GetString(),
                        outcome = "Sent"
                    }
                }
            },
            messages = new[] { "Invitations processed." },
            success = true
        }));
    }

    private async Task<Seller> SellerAsync(WebApiHost<Program> server, SellerState state = SellerState.Active,
        params (Guid Identity, MemberRole Role)[] others)
    {
        var seller = Seller.Create($"Seller {Guid.NewGuid():N}"[..20], "BR", DateTimeOffset.UtcNow);
        seller.State = state;
        Member.Create(seller, _owner, "Olga", $"olga-{Guid.NewGuid():N}@example.com", MemberRole.Owner,
            DateTimeOffset.UtcNow);
        foreach (var (identity, role) in others)
        {
            Member.Create(seller, identity, null, $"{role}-{Guid.NewGuid():N}@example.com".ToLowerInvariant(), role,
                DateTimeOffset.UtcNow);
        }

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        await context.SaveChangesAsync(Token);

        return seller;
    }

    private HttpRequestMessage Request(HttpMethod method, string path, object? body = null, Guid? caller = null,
        bool platformAdmin = false)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",
            Fixture.IssueToken(caller ?? _owner, platformAdmin));

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static string Error(JsonElement envelope) => envelope.GetProperty("errors")[0].GetString()!;

    [FunctionalTheory]
    [InlineData("GET", "/members")]
    [InlineData("POST", "/member-invitations")]
    [InlineData("DELETE", "/member-invitations/7d1c8c35-2a3e-4b2f-9d7e-6a5b4c3d2e1f")]
    public async Task GivenNoToken_WhenCalled_ThenItIsRefusedAs401(string method, string path)
    {
        // Given
        var server = StartServer();

        // When
        var response = await server.Client.SendAsync(
            new HttpRequestMessage(new HttpMethod(method), $"/api/sellers/{Guid.NewGuid()}{path}"), Token);

        // Then
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenAnOwner_WhenTheyInviteThenRevoke_ThenTheInvitationIsListedOpenThenGone()
    {
        // Given
        HeimdallInvites();
        var server = StartServer();
        var seller = await SellerAsync(server);
        var email = Unique();
        var path = $"/api/sellers/{seller.PublicId}";

        // When
        var invited = await server.Client.SendAsync(
            Request(HttpMethod.Post, $"{path}/member-invitations", new { email, role = "Viewer" }), Token);
        var listed = await JsonAsync(await server.Client.SendAsync(Request(HttpMethod.Get, $"{path}/members"), Token));

        // Then
        Assert.Equal(HttpStatusCode.Created, invited.StatusCode);
        var id = (await JsonAsync(invited)).GetProperty("data").GetProperty("id").GetGuid();
        Assert.Contains(InvitationsRequest, Fixture.Heimdall.Requests);
        Assert.Contains(Fixture.Hermes.Bodies, body => body.Contains(email) && body.Contains(seller.Name));
        var invitation = listed.GetProperty("data").GetProperty("invitations").EnumerateArray()
            .Single(x => x.GetProperty("id").GetGuid() == id);
        Assert.Equal("Viewer", invitation.GetProperty("role").GetString());
        Assert.Equal("Olga", listed.GetProperty("data").GetProperty("members")[0].GetProperty("name").GetString());

        // When
        var revoked = await server.Client.SendAsync(Request(HttpMethod.Delete, $"{path}/member-invitations/{id}"),
            Token);
        var again = await JsonAsync(await server.Client.SendAsync(Request(HttpMethod.Get, $"{path}/members"), Token));

        // Then
        Assert.Equal(HttpStatusCode.OK, revoked.StatusCode);
        Assert.Empty(again.GetProperty("data").GetProperty("invitations").EnumerateArray());
    }

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheyListAndInvite_ThenTheyReadButMayNotInvite()
    {
        // Given
        var server = StartServer();
        var admin = Guid.NewGuid();
        var seller = await SellerAsync(server, others: (admin, MemberRole.Admin));
        var path = $"/api/sellers/{seller.PublicId}";

        // When
        var list = await server.Client.SendAsync(Request(HttpMethod.Get, $"{path}/members", caller: admin), Token);
        var invite = await server.Client.SendAsync(Request(HttpMethod.Post, $"{path}/member-invitations",
            new { email = Unique(), role = "Viewer" }, caller: admin), Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
        Assert.Equal(2, (await JsonAsync(list)).GetProperty("data").GetProperty("members").GetArrayLength());
        Assert.Equal(HttpStatusCode.Forbidden, invite.StatusCode);
        Assert.Equal(SellerAccessMessages.RoleForbids, Error(await JsonAsync(invite)));
    }

    [FunctionalTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenSomeoneNotAMember_WhenTheyListTheMembers_ThenTheSellerIsAsIfItDidNotExist(
        bool platformAdmin)
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Get,
            $"/api/sellers/{seller.PublicId}/members", caller: Guid.NewGuid(), platformAdmin: platformAdmin), Token);

        // Then
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(SellerAccessMessages.NotFound, Error(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenABadRole_WhenInvited_ThenItIsRefusedWithTheFieldError()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Post,
            $"/api/sellers/{seller.PublicId}/member-invitations", new { email = Unique(), role = "Boss" }), Token);

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(MemberInvitationMessages.RoleInvalid, Error(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenAnAddressAlreadyAMember_WhenInvited_ThenItIsAConflict()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        var member = seller.Members[0].Email;

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Post,
            $"/api/sellers/{seller.PublicId}/member-invitations", new { email = member, role = "Admin" }), Token);

        // Then
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(MemberInvitationMessages.AlreadyMember, Error(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenASuspendedSeller_WhenItsOwnerInvites_ThenItIsReadOnly()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, SellerState.Suspended);

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Post,
            $"/api/sellers/{seller.PublicId}/member-invitations", new { email = Unique(), role = "Admin" }), Token);

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(SellerAccessMessages.Suspended, Error(await JsonAsync(response)));
    }

    private static Guid MemberId(Seller seller, Guid identity) =>
        seller.Members.Single(x => x.HeimdallIdentityId == identity).PublicId;

    private async Task<int> OwnersAsync(WebApiHost<Program> server, Seller seller)
    {
        await using var scope = server.Services.CreateAsyncScope();

        return await scope.ServiceProvider.GetRequiredService<AppDbContext>().Members
            .CountAsync(x => x.Seller.PublicId == seller.PublicId && x.Role == MemberRole.Owner, Token);
    }

    [FunctionalFact]
    public async Task GivenAnOwner_WhenTheyChangeAViewersRole_ThenTheListShowsItAndTheChangeIsRecorded()
    {
        // Given
        var server = StartServer();
        var viewer = Guid.NewGuid();
        var seller = await SellerAsync(server, others: (viewer, MemberRole.Viewer));
        var path = $"/api/sellers/{seller.PublicId}";

        // When
        var changed = await server.Client.SendAsync(Request(HttpMethod.Put,
            $"{path}/members/{MemberId(seller, viewer)}/role", new { role = "admin" }), Token);
        var listed = await JsonAsync(await server.Client.SendAsync(Request(HttpMethod.Get, $"{path}/members"), Token));

        // Then
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal("Admin", (await JsonAsync(changed)).GetProperty("data").GetProperty("role").GetString());
        Assert.Contains(listed.GetProperty("data").GetProperty("members").EnumerateArray(),
            x => x.GetProperty("identityId").GetGuid() == viewer && x.GetProperty("role").GetString() == "Admin");
        await using var scope = server.Services.CreateAsyncScope();
        var entry = await scope.ServiceProvider.GetRequiredService<AppDbContext>().ChangeEntries
            .SingleAsync(x => x.Seller.PublicId == seller.PublicId && x.RecordKind == ChangeRecordKind.Member, Token);
        Assert.Equal(_owner, entry.Actor);
    }

    [FunctionalFact]
    public async Task GivenTheOnlyOwner_WhenTheyDemoteThemselvesOrLeave_ThenTheSellerKeepsThem()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        var path = $"/api/sellers/{seller.PublicId}";

        // When
        var demoted = await server.Client.SendAsync(Request(HttpMethod.Put,
            $"{path}/members/{MemberId(seller, _owner)}/role", new { role = "Admin" }), Token);
        var left = await server.Client.SendAsync(Request(HttpMethod.Post, $"{path}/leave"), Token);

        // Then
        Assert.Equal(HttpStatusCode.Conflict, demoted.StatusCode);
        Assert.Equal(MemberMessages.LastOwner, Error(await JsonAsync(demoted)));
        Assert.Equal(HttpStatusCode.Conflict, left.StatusCode);
        Assert.Equal(1, await OwnersAsync(server, seller));
    }

    [FunctionalTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GivenTwoOwners_WhenEachDemotesOrRemovesTheOtherAtOnce_ThenOneIsRefusedAndAnOwnerRemains(
        bool remove)
    {
        // Given
        var server = StartServer();
        var other = Guid.NewGuid();
        var seller = await SellerAsync(server, others: (other, MemberRole.Owner));
        var path = $"/api/sellers/{seller.PublicId}";

        HttpRequestMessage Against(Guid target, Guid caller) => remove
            ? Request(HttpMethod.Delete, $"{path}/members/{MemberId(seller, target)}", caller: caller)
            : Request(HttpMethod.Put, $"{path}/members/{MemberId(seller, target)}/role", new { role = "Viewer" },
                caller);

        // When
        var responses = await Task.WhenAll(server.Client.SendAsync(Against(other, _owner), Token),
            server.Client.SendAsync(Against(_owner, other), Token));

        // Then
        var codes = responses.Select(response => response.StatusCode).ToList();
        Assert.Contains(HttpStatusCode.OK, codes);
        Assert.DoesNotContain(HttpStatusCode.InternalServerError, codes);
        Assert.Equal(1, await OwnersAsync(server, seller));
    }

    [FunctionalFact]
    public async Task GivenARemovedMember_WhenTheyCallTheSellerAgain_ThenTheyAreToldTheyAreNoLongerAMember()
    {
        // Given
        var server = StartServer();
        var viewer = Guid.NewGuid();
        var seller = await SellerAsync(server, others: (viewer, MemberRole.Viewer));
        var path = $"/api/sellers/{seller.PublicId}";

        // When
        var removed = await server.Client.SendAsync(Request(HttpMethod.Delete,
            $"{path}/members/{MemberId(seller, viewer)}"), Token);
        var again = await server.Client.SendAsync(Request(HttpMethod.Get, $"{path}/members", caller: viewer), Token);
        var theirs = await JsonAsync(await server.Client.SendAsync(Request(HttpMethod.Get, "/api/me/sellers",
            caller: viewer), Token));

        // Then
        Assert.Equal(HttpStatusCode.OK, removed.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, again.StatusCode);
        Assert.Equal(SellerAccessMessages.NoLongerMember, Error(await JsonAsync(again)));
        Assert.Empty(theirs.GetProperty("data").GetProperty("sellers").EnumerateArray());
    }

    [FunctionalFact]
    public async Task GivenAViewerOfASuspendedSeller_WhenTheyLeave_ThenTheyAreGoneWhileItsOwnerCannotRemoveAnyone()
    {
        // Given
        var server = StartServer();
        var viewer = Guid.NewGuid();
        var admin = Guid.NewGuid();
        var seller = await SellerAsync(server, SellerState.Suspended, (viewer, MemberRole.Viewer),
            (admin, MemberRole.Admin));
        var path = $"/api/sellers/{seller.PublicId}";

        // When
        var left = await server.Client.SendAsync(Request(HttpMethod.Post, $"{path}/leave", caller: viewer), Token);
        var removal = await server.Client.SendAsync(Request(HttpMethod.Delete,
            $"{path}/members/{MemberId(seller, admin)}"), Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, left.StatusCode);
        Assert.Equal(MemberMessages.Left, (await JsonAsync(left)).GetProperty("messages")[0].GetString());
        Assert.Equal(HttpStatusCode.Forbidden, removal.StatusCode);
        Assert.Equal(SellerAccessMessages.Suspended, Error(await JsonAsync(removal)));
    }

    [FunctionalFact]
    public async Task GivenABadRoleOrAnUnknownMember_WhenAnOwnerChangesARole_ThenItSaysWhich()
    {
        // Given
        var server = StartServer();
        var viewer = Guid.NewGuid();
        var seller = await SellerAsync(server, others: (viewer, MemberRole.Viewer));
        var path = $"/api/sellers/{seller.PublicId}";

        // When
        var bad = await server.Client.SendAsync(Request(HttpMethod.Put,
            $"{path}/members/{MemberId(seller, viewer)}/role", new { role = "Boss" }), Token);
        var unknown = await server.Client.SendAsync(Request(HttpMethod.Put,
            $"{path}/members/{Guid.NewGuid()}/role", new { role = "Admin" }), Token);

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal(MemberMessages.RoleInvalid, Error(await JsonAsync(bad)));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(MemberMessages.NotFound, Error(await JsonAsync(unknown)));
    }
}
