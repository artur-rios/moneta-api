using System.Text.Json;
using ArturRios.Mediator.Command;
using ArturRios.Mediator.Query;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.AppApi;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using ArturRios.Util.WebApi.Security.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Options;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     UC-40: members search and view the seller's customers; an Owner or Admin exports one's data, and deletes one's
///     personal data (UC-41).
/// </summary>
[Route("api/sellers/{sellerId:guid}/customers")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class SellerCustomersController(
    CommandMediator commandMediator,
    QueryMediator queryMediator,
    IOptions<JsonOptions> json) : Controller
{
    private Guid Caller => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>
    ///     The seller's customers whose email, name or reference contains <c>search</c>, ignoring case, or the newest
    ///     without one; at most 100, the newest first (FR-CU-04). 404 for a seller the member is not in.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<IReadOnlyList<SellerCustomerView>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<IReadOnlyList<SellerCustomerView>>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<IReadOnlyList<SellerCustomerView>>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<IReadOnlyList<SellerCustomerView>?>>> Search(Guid sellerId,
        [FromQuery] string? search) =>
        (await queryMediator.ExecuteQueryAsync<SearchSellerCustomersQuery, SellerCustomersQueryOutput>(
            new SearchSellerCustomersQuery { SellerId = sellerId, IdentityId = Caller, Search = search },
            HttpContext.RequestAborted))
        .Select(output => output.Customers)
        .ToActionResult(statusMap: SellerCustomerMessages.StatusCodes);

    /// <summary>
    ///     A customer of the seller, with their details, subscriptions, and bills with their payments, refunds and
    ///     receipt; 404 for another seller's (AF-03).
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<DataOutput<SellerCustomerDetailView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SellerCustomerDetailView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<SellerCustomerDetailView>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<SellerCustomerDetailView?>>> Get(Guid sellerId, Guid id) =>
        (await queryMediator.ExecuteQueryAsync<GetSellerCustomerQuery, SellerCustomerQueryOutput>(
            new GetSellerCustomerQuery { SellerId = sellerId, IdentityId = Caller, CustomerId = id },
            HttpContext.RequestAborted))
        .Select(output => output.Customer)
        .ToActionResult(statusMap: SellerCustomerMessages.StatusCodes);

    /// <summary>
    ///     Everything Moneta keeps about the customer for the seller, as one JSON file to hand them on their request
    ///     (FR-CU-05): their details, subscriptions, bills, payments, refunds, receipts and saved methods. 403 for a
    ///     Viewer (AF-04); 404 for another seller's customer. A refusal is answered as every other, not as a file.
    /// </summary>
    [HttpGet("{id:guid}/export")]
    [ProducesResponseType<CustomerExport>(StatusCodes.Status200OK, "application/json")]
    [ProducesResponseType<DataOutput<CustomerExport>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<CustomerExport>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<CustomerExport>>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Export(Guid sellerId, Guid id)
    {
        var output = await queryMediator.ExecuteQueryAsync<ExportSellerCustomerQuery, CustomerExportQueryOutput>(
            new ExportSellerCustomerQuery { SellerId = sellerId, IdentityId = Caller, CustomerId = id },
            HttpContext.RequestAborted);

        if (output is { Success: true, Data: { } exported })
        {
            return File(JsonSerializer.SerializeToUtf8Bytes(exported.Export, json.Value.JsonSerializerOptions),
                "application/json", $"customer-{id}.json");
        }

        IConvertToActionResult refused = output.Select(found => found.Export)
            .ToActionResult(statusMap: SellerCustomerMessages.StatusCodes);

        return refused.Convert();
    }

    /// <summary>
    ///     Deletes the customer's personal data, on their request (UC-41): their subscriptions canceled at once, their
    ///     saved methods removed at the companies, and their name, email, tax number and reference erased; their bills,
    ///     payments, refunds and receipts are kept until their retention ends. The app gets <c>customer.deleted</c>. 403
    ///     for a Viewer (AF-01) or a suspended seller; 404 for another seller's customer (AF-04); 409 when already deleted
    ///     (AF-02) or while a payment of theirs is being confirmed; 503 when it could not be saved.
    /// </summary>
    [HttpPost("{id:guid}/erase")]
    [ProducesResponseType<DataOutput<SellerCustomerView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SellerCustomerView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<SellerCustomerView>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<SellerCustomerView>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<SellerCustomerView>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<SellerCustomerView>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<SellerCustomerView?>>> Erase(Guid sellerId, Guid id) =>
        (await commandMediator.ExecuteCommandAsync<EraseSellerCustomerCommand, ErasedCustomerCommandOutput>(
            new EraseSellerCustomerCommand { SellerId = sellerId, ActingIdentityId = Caller, CustomerId = id }))
        .Select(output => output.Customer)
        .ToActionResult(statusMap: SellerCustomerMessages.StatusCodes);
}
