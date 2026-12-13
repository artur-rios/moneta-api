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

public class SellerSettingsControllerTests(FunctionalFixture fixture) : FunctionalTest(fixture)
{
    private readonly Guid _person = Guid.NewGuid();

    private async Task<Seller> SellerAsync(WebApiHost<Program> server, MemberRole role,
        SellerState state = SellerState.Active, bool invoicesOn = false)
    {
        var seller = Seller.Create($"Settings {Guid.NewGuid():N}"[..24], "BR", DateTimeOffset.UtcNow);
        seller.State = state;
        if (invoicesOn)
        {
            seller.TaxNumber = "11222333000181";
            seller.InvoicesOn = true;
        }

        Member.Create(seller, _person, "Ada", $"ada-{Guid.NewGuid():N}@example.com", role, DateTimeOffset.UtcNow);

        await using var scope = server.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        context.Sellers.Add(seller);
        await context.SaveChangesAsync(Token);

        return seller;
    }

    private HttpRequestMessage Request(HttpMethod method, Seller seller, object? body = null)
    {
        var request = new HttpRequestMessage(method, $"/api/sellers/{seller.PublicId}/settings");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", Fixture.IssueToken(_person));

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private static object Settings(string? taxNumber = "12.ABC.345/01DE-35", int suspensionDays = 60,
        string country = "BR") => new
        {
            name = "Renamed shop",
            country,
            taxNumber,
            suspensionDays,
            retentionYears = 10,
            customerCouponCodes = true
        };

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(Token);

    private static string[] Errors(JsonElement envelope) =>
        [.. envelope.GetProperty("errors").EnumerateArray().Select(error => error.GetString()!)];

    [FunctionalFact]
    public async Task GivenAnAdmin_WhenTheySaveTheSettings_ThenTheyAreReadBackAndRecorded()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, MemberRole.Admin);

        // When
        var saved = await server.Client.SendAsync(Request(HttpMethod.Put, seller, Settings()), Token);
        var read = await server.Client.SendAsync(Request(HttpMethod.Get, seller), Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        var data = (await JsonAsync(read)).GetProperty("data");
        Assert.Equal("Renamed shop", data.GetProperty("name").GetString());
        Assert.Equal("12ABC34501DE35", data.GetProperty("taxNumber").GetString());
        Assert.Equal(60, data.GetProperty("suspensionDays").GetInt32());
        Assert.Equal(10, data.GetProperty("retentionYears").GetInt32());
        Assert.True(data.GetProperty("customerCouponCodes").GetBoolean());
        Assert.False(data.GetProperty("invoicesOn").GetBoolean());
        await using var scope = server.Services.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<AppDbContext>().ChangeEntries
            .CountAsync(x => x.Seller.PublicId == seller.PublicId && x.RecordKind == ChangeRecordKind.Settings, Token));
    }

    [FunctionalFact]
    public async Task GivenAViewer_WhenTheyReadAndSave_ThenTheyReadButMayNotSave()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, MemberRole.Viewer);

        // When
        var read = await server.Client.SendAsync(Request(HttpMethod.Get, seller), Token);
        var saved = await server.Client.SendAsync(Request(HttpMethod.Put, seller, Settings()), Token);

        // Then
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, saved.StatusCode);
        Assert.Equal([SellerAccessMessages.RoleForbids], Errors(await JsonAsync(saved)));
    }

    [FunctionalFact]
    public async Task GivenInvalidFields_WhenSaved_ThenEachIsNamedInA400()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, MemberRole.Owner);

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Put, seller,
            Settings("529.982.247-24", 91)), Token);

        // Then
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal([SellerSettingsMessages.TaxNumberInvalid, SellerSettingsMessages.SuspensionDaysOutOfRange],
            Errors(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenInvoicesOn_WhenTheTaxNumberIsCleared_ThenItIsAConflict()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, MemberRole.Owner, invoicesOn: true);

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Put, seller, Settings(null)), Token);

        // Then
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal([SellerSettingsMessages.TaxNumberNeededForInvoices], Errors(await JsonAsync(response)));
    }

    [FunctionalFact]
    public async Task GivenASuspendedSeller_WhenItsOwnerSaves_ThenItIsForbidden()
    {
        // Given
        var server = StartServer();
        var seller = await SellerAsync(server, MemberRole.Owner, SellerState.Suspended);

        // When
        var response = await server.Client.SendAsync(Request(HttpMethod.Put, seller, Settings()), Token);

        // Then
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal([SellerAccessMessages.Suspended], Errors(await JsonAsync(response)));
    }
}
