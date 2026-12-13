using ArturRios.Mediator.Command;
using ArturRios.Mediator.Query;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using ArturRios.Util.WebApi.Security.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     Platform → Sellers (UC-03, FR-PL-10, FR-PL-11): the platform admin alone (FR-AU-03) lists the sellers, without
///     anything inside them, and suspends or reactivates them.
/// </summary>
[Route("api/platform/sellers")]
[RoleRequirement((int)CallerKind.PlatformAdmin)]
public class PlatformSellersController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    /// <summary>The sellers by name, with their state, creation date and number of members; <c>state</c> keeps those in one state.</summary>
    [HttpGet("")]
    [ProducesResponseType<PaginatedOutput<PlatformSellerQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<PaginatedOutput<PlatformSellerQueryOutput>>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PaginatedOutput<PlatformSellerQueryOutput>>> List(
        [FromQuery] ListPlatformSellersQuery query) =>
        (await queryMediator.ExecutePaginatedQueryAsync<ListPlatformSellersQuery, PlatformSellerQueryOutput>(query,
            HttpContext.RequestAborted)).ToActionResult(statusMap: PlatformSellerMessageMap.StatusCodes);

    /// <summary>
    ///     Suspends an active seller: its apps and checkouts are refused, its subscriptions wait, and its members may only
    ///     read. Recorded in its change history. 409 when it is already suspended.
    /// </summary>
    [HttpPost("{id:guid}/suspend")]
    [ProducesResponseType<DataOutput<PlatformSellerCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<PlatformSellerCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<PlatformSellerCommandOutput>>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<DataOutput<PlatformSellerCommandOutput?>>> Suspend(Guid id) =>
        ChangeStateAsync(id, SellerState.Suspended);

    /// <summary>
    ///     Reactivates a suspended seller: everything works again, and the renewals that came due meanwhile run. Recorded in
    ///     its change history. 409 when it is already active.
    /// </summary>
    [HttpPost("{id:guid}/reactivate")]
    [ProducesResponseType<DataOutput<PlatformSellerCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<PlatformSellerCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<PlatformSellerCommandOutput>>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<DataOutput<PlatformSellerCommandOutput?>>> Reactivate(Guid id) =>
        ChangeStateAsync(id, SellerState.Active);

    private async Task<ActionResult<DataOutput<PlatformSellerCommandOutput?>>> ChangeStateAsync(Guid id,
        SellerState state) =>
        (await commandMediator.ExecuteCommandAsync<ChangeSellerStateCommand, PlatformSellerCommandOutput>(
            new ChangeSellerStateCommand
            {
                SellerId = id,
                State = state,
                ActingIdentityId = HttpContext.GetUser<MonetaCaller>()!.Id
            }))
        .ToActionResult(statusMap: PlatformSellerMessageMap.StatusCodes);
}
