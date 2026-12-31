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

public class ManualPixControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();

    private async Task<Seller> SellerAsync(WebApiHost<Program> server, MemberRole role = MemberRole.Owner,
        SellerState state = SellerState.Active, Guid? person = null)
    {
        var seller = Seller.Create($"Pix {Guid.NewGuid():N}"[..24], "BR", DateTimeOffset.UtcNow);
        seller.State = state;
        Member.Create(seller, person ?? _person, "Ada", $"ada-{Guid.NewGuid():N}@example.com", role,
            DateTimeOffset.UtcNow);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        await context.SaveChangesAsync(Token);

        return seller;
    }

    private HttpRequestMessage Request(HttpMethod method, Seller seller, object? body = null)
    {
        var request = new HttpRequestMessage(method, $"/api/sellers/{seller.PublicId}/manual-pix");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.IssueToken(_person));

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private Task<HttpResponseMessage> PutAsync(WebApiHost<Program> server, Seller seller,
        string? pixKey = "529.982.247-25", string? receiverName = " Ada Lovelace ", string? receiverCity = "Sao Paulo") =>
        server.Client.SendAsync(Request(HttpMethod.Put, seller, new { pixKey, receiverName, receiverCity }), Token);

    private Task<HttpResponseMessage> DeleteAsync(WebApiHost<Program> server, Seller seller) =>
        server.Client.SendAsync(Request(HttpMethod.Delete, seller), Token);

    private static Task<List<ManualPix>> RowsAsync(WebApiHost<Program> server, Seller seller) =>
        QueryDatabaseAsync(server, context => context.ManualPixes.AsNoTracking()
            .Where(x => x.Id == seller.Id).ToListAsync(Token));

    private static Task<List<ChangeEntry>> ChangesAsync(WebApiHost<Program> server, Seller seller) =>
        QueryDatabaseAsync(server, context => context.ChangeEntries.AsNoTracking()
            .Where(x => x.SellerId == seller.Id).OrderBy(x => x.Id).ToListAsync(Token));

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static bool OnIn(string change) =>
        JsonDocument.Parse(change).RootElement.GetProperty("manualPix").GetProperty("on").GetBoolean();

    private static string[] Errors(JsonElement envelope) =>
        [.. envelope.GetProperty("errors").EnumerateArray().Select(error => error.GetString()!)];

    [FunctionalFact]
    public async Task GivenAnOwner_WhenTheyTurnManualPixOn_ThenItIsSavedUnderTheSellerAnsweredAndRecorded()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);

        // When
        var response = await PutAsync(server, seller);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var envelope = await JsonAsync(response);
        var data = envelope.GetProperty("data");
        Assert.True(data.GetProperty("on").GetBoolean());
        Assert.Equal("52998224725", data.GetProperty("pixKey").GetString());
        Assert.Equal("Ada Lovelace", data.GetProperty("receiverName").GetString());
        Assert.Equal("Sao Paulo", data.GetProperty("receiverCity").GetString());
        Assert.Equal(ManualPixMessages.TurnedOn, envelope.GetProperty("messages")[0].GetString());
        var row = Assert.Single(await RowsAsync(server, seller));
        Assert.Equal((seller.Id, true, "52998224725", "Ada Lovelace", "Sao Paulo"),
            (row.Id, row.On, row.PixKey, row.ReceiverName, row.ReceiverCity));
        var change = Assert.Single(await ChangesAsync(server, seller));
        Assert.Equal((ChangeRecordKind.PaymentAccount, seller.PublicId, _person),
            (change.RecordKind, change.RecordId, change.Actor));
        Assert.Null(change.Before);
        Assert.Contains("52998224725", change.After);
    }

    [FunctionalTheory]
    [InlineData("11.222.333/0001-81", "11222333000181")]
    [InlineData("12.abc.345/01de-35", "12ABC34501DE35")]
    [InlineData("Loja@Example.com", "loja@example.com")]
    [InlineData("+55 (11) 98765-4321", "+5511987654321")]
    [InlineData("123E4567-E89B-12D3-A456-426655440000", "123e4567-e89b-12d3-a456-426655440000")]
    public async Task GivenEachKindOfPixKey_WhenAnOwnerTurnsManualPixOn_ThenItIsKeptAsThePixStandardWritesIt(
        string pixKey, string kept)
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);

        // When
        var response = await PutAsync(server, seller, pixKey);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(kept, (await JsonAsync(response)).GetProperty("data").GetProperty("pixKey").GetString());
        Assert.Equal(kept, Assert.Single(await RowsAsync(server, seller)).PixKey);
    }

    [FunctionalFact]
    public async Task GivenManualPixOn_WhenTheOwnerTurnsItOnWithAnotherKeyAndThenTheSame_ThenOneRowChangesOnce()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(server, seller)).StatusCode);

        // When
        var changed = await PutAsync(server, seller, "loja@example.com", "Ada Lovelace", "Campinas");
        var same = await PutAsync(server, seller, "LOJA@example.com", "Ada Lovelace", "Campinas");

        // Then
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        var row = Assert.Single(await RowsAsync(server, seller));
        Assert.Equal((true, "loja@example.com", "Campinas"), (row.On, row.PixKey, row.ReceiverCity));
        var changes = await ChangesAsync(server, seller);
        Assert.Equal(2, changes.Count);
        Assert.Contains("52998224725", changes[1].Before);
        Assert.Contains("loja@example.com", changes[1].After);
    }

    [FunctionalTheory]
    [InlineData(MemberRole.Admin)]
    [InlineData(MemberRole.Viewer)]
    public async Task GivenAnAdminOrViewer_WhenTheyTurnManualPixOnOrOff_ThenItIsForbiddenAndNothingIsSaved(
        MemberRole role)
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, role);

        // When
        var put = await PutAsync(server, seller);
        var delete = await DeleteAsync(server, seller);

        // Then (AF-01)
        Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
        Assert.Equal([SellerAccessMessages.RoleForbids], Errors(await JsonAsync(put)));
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        Assert.Equal([SellerAccessMessages.RoleForbids], Errors(await JsonAsync(delete)));
        Assert.Empty(await RowsAsync(server, seller));
        Assert.Empty(await ChangesAsync(server, seller));
    }

    [FunctionalFact]
    public async Task GivenNoKeyNameOrCity_WhenAnOwnerTurnsManualPixOn_ThenItIsABadRequestNamingEachField()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);

        // When
        var missing = await PutAsync(server, seller, null, " ", null);
        var invalid = await PutAsync(server, seller, "529.982.247-24", new string('n', 26), new string('c', 16));
        var phone = await PutAsync(server, seller, "11987654321");

        // Then (AF-02)
        Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
        Assert.Equal(
            [
                ManualPixMessages.PixKeyRequired, ManualPixMessages.ReceiverNameRequired,
                ManualPixMessages.ReceiverCityRequired
            ],
            Errors(await JsonAsync(missing)));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(
            [
                ManualPixMessages.PixKeyInvalid, ManualPixMessages.ReceiverNameTooLong,
                ManualPixMessages.ReceiverCityTooLong
            ],
            Errors(await JsonAsync(invalid)));
        Assert.Equal(HttpStatusCode.BadRequest, phone.StatusCode);
        Assert.Equal([ManualPixMessages.PixKeyInvalid], Errors(await JsonAsync(phone)));
        Assert.Empty(await RowsAsync(server, seller));
        Assert.Empty(await ChangesAsync(server, seller));
    }

    [FunctionalFact]
    public async Task GivenManualPixOn_WhenTheOwnerTurnsItOffTwice_ThenOnlyItsOnStateChangesAndItIsRecordedOnce()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(server, seller)).StatusCode);

        // When
        var off = await DeleteAsync(server, seller);
        var again = await DeleteAsync(server, seller);

        // Then (AF-03: the row, its key, name and city stay, so nothing made while it was on loses what it needs)
        Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        var envelope = await JsonAsync(off);
        var data = envelope.GetProperty("data");
        Assert.False(data.GetProperty("on").GetBoolean());
        Assert.Equal("52998224725", data.GetProperty("pixKey").GetString());
        Assert.Equal(ManualPixMessages.TurnedOff, envelope.GetProperty("messages")[0].GetString());
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.False((await JsonAsync(again)).GetProperty("data").GetProperty("on").GetBoolean());
        var row = Assert.Single(await RowsAsync(server, seller));
        Assert.Equal((false, "52998224725", "Ada Lovelace", "Sao Paulo"),
            (row.On, row.PixKey, row.ReceiverName, row.ReceiverCity));
        var changes = await ChangesAsync(server, seller);
        Assert.Equal(2, changes.Count);
        Assert.True(OnIn(changes[1].Before!));
        Assert.False(OnIn(changes[1].After!));
    }

    [FunctionalFact]
    public async Task GivenManualPixTurnedOff_WhenTheOwnerTurnsItOnAgain_ThenTheSameRowIsOn()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(server, seller)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await DeleteAsync(server, seller)).StatusCode);

        // When
        var response = await PutAsync(server, seller);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(Assert.Single(await RowsAsync(server, seller)).On);
        Assert.Equal(3, (await ChangesAsync(server, seller)).Count);
    }

    [FunctionalFact]
    public async Task GivenASellerThatNeverHadManualPix_WhenItsOwnerTurnsItOff_ThenItIsAnsweredOffAndNothingIsSaved()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);

        // When
        var response = await DeleteAsync(server, seller);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await JsonAsync(response)).GetProperty("data");
        Assert.False(data.GetProperty("on").GetBoolean());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("pixKey").ValueKind);
        Assert.Empty(await RowsAsync(server, seller));
        Assert.Empty(await ChangesAsync(server, seller));
    }

    [FunctionalFact]
    public async Task GivenASuspendedSeller_WhenItsOwnerTurnsManualPixOnOrOff_ThenItIsForbidden()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, state: SellerState.Suspended);

        // When
        var put = await PutAsync(server, seller);
        var delete = await DeleteAsync(server, seller);

        // Then (AF-04)
        Assert.Equal(HttpStatusCode.Forbidden, put.StatusCode);
        Assert.Equal([SellerAccessMessages.Suspended], Errors(await JsonAsync(put)));
        Assert.Equal(HttpStatusCode.Forbidden, delete.StatusCode);
        Assert.Equal([SellerAccessMessages.Suspended], Errors(await JsonAsync(delete)));
        Assert.Empty(await RowsAsync(server, seller));
    }

    [FunctionalFact]
    public async Task GivenAnotherSellersOwner_WhenTheyTurnASellersManualPixOnOrOff_ThenTheSellerDoesNotExistForThem()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, person: Guid.NewGuid());
        await SellerAsync(server);

        // When
        var put = await PutAsync(server, seller);
        var delete = await DeleteAsync(server, seller);

        // Then (every request stays within its seller)
        Assert.Equal(HttpStatusCode.NotFound, put.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        Assert.Empty(await RowsAsync(server, seller));
    }

    private Task<HttpResponseMessage> GetAsync(WebApiHost<Program> server, Seller seller) =>
        server.Client.SendAsync(Request(HttpMethod.Get, seller), Token);

    [FunctionalTheory]
    [InlineData(MemberRole.Owner)]
    [InlineData(MemberRole.Admin)]
    [InlineData(MemberRole.Viewer)]
    public async Task GivenASellerThatNeverHadManualPix_WhenAnyMemberReadsIt_ThenItIsAnsweredOffWithNothing(
        MemberRole role)
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, role);

        // When
        var response = await GetAsync(server, seller);

        // Then
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var envelope = await JsonAsync(response);
        var data = envelope.GetProperty("data");
        Assert.False(data.GetProperty("on").GetBoolean());
        Assert.Equal(JsonValueKind.Null, data.GetProperty("pixKey").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("receiverName").ValueKind);
        Assert.Equal(JsonValueKind.Null, data.GetProperty("receiverCity").ValueKind);
        Assert.Equal(ManualPixMessages.Retrieved, envelope.GetProperty("messages")[0].GetString());
        Assert.Empty(await RowsAsync(server, seller));
    }

    [FunctionalFact]
    public async Task GivenManualPixTurnedOnAndThenOff_WhenTheOwnerReadsItEachTime_ThenItIsAnsweredAsItIs()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);
        Assert.Equal(HttpStatusCode.OK, (await PutAsync(server, seller)).StatusCode);

        // When
        var on = (await JsonAsync(await GetAsync(server, seller))).GetProperty("data");
        Assert.Equal(HttpStatusCode.OK, (await DeleteAsync(server, seller)).StatusCode);
        var off = (await JsonAsync(await GetAsync(server, seller))).GetProperty("data");

        // Then
        Assert.True(on.GetProperty("on").GetBoolean());
        Assert.Equal("52998224725", on.GetProperty("pixKey").GetString());
        Assert.Equal("Ada Lovelace", on.GetProperty("receiverName").GetString());
        Assert.Equal("Sao Paulo", on.GetProperty("receiverCity").GetString());
        Assert.False(off.GetProperty("on").GetBoolean());
        Assert.Equal("52998224725", off.GetProperty("pixKey").GetString());
        Assert.Equal("Ada Lovelace", off.GetProperty("receiverName").GetString());
        Assert.Equal("Sao Paulo", off.GetProperty("receiverCity").GetString());
    }

    [FunctionalFact]
    public async Task GivenASuspendedSellerWithManualPixOn_WhenAViewerReadsIt_ThenItIsAnswered()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, MemberRole.Viewer, SellerState.Suspended);
        await using (var scope = server.Services.CreateAsyncScope())
        {
            var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var tracked = await context.Sellers.SingleAsync(x => x.Id == seller.Id, Token);
            context.ManualPixes.Add(ManualPix.TurnOnFor(tracked, "loja@example.com", "Ada Lovelace", "Recife",
                Guid.NewGuid(), DateTimeOffset.UtcNow));
            await context.SaveChangesAsync(Token);
        }

        // When
        var response = await GetAsync(server, seller);

        // Then (a suspended seller is read, not changed)
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var data = (await JsonAsync(response)).GetProperty("data");
        Assert.True(data.GetProperty("on").GetBoolean());
        Assert.Equal("loja@example.com", data.GetProperty("pixKey").GetString());
    }

    [FunctionalFact]
    public async Task GivenAnotherSellersOwnerOrNoToken_WhenASellersManualPixIsRead_ThenItIsNotFoundOrUnauthorized()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, person: Guid.NewGuid());
        await SellerAsync(server);

        // When
        var stranger = await GetAsync(server, seller);
        var anonymous = await server.Client.GetAsync($"/api/sellers/{seller.PublicId}/manual-pix", Token);

        // Then
        Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);
        Assert.Equal([SellerAccessMessages.NotFound], Errors(await JsonAsync(stranger)));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
    }

    [FunctionalFact]
    public async Task GivenNoToken_WhenManualPixIsTurnedOn_ThenItIsUnauthorized()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server);

        // When
        var response = await server.Client.PutAsJsonAsync($"/api/sellers/{seller.PublicId}/manual-pix",
            new { pixKey = "52998224725", receiverName = "Ada", receiverCity = "Sao Paulo" }, Token);

        // Then
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(await RowsAsync(server, seller));
    }
}
