using ArturRios.Mediator.Command;
using ArturRios.Mediator.Query;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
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
///     Platform → Seller invitations (UC-01, FR-PL-01 to FR-PL-05): the platform admin alone (FR-AU-03) invites addresses
///     to create sellers, lists the invitations and revokes open ones.
/// </summary>
[Route("api/platform/seller-invitations")]
[RoleRequirement((int)CallerKind.PlatformAdmin)]
public class PlatformSellerInvitationsController(CommandMediator commandMediator, QueryMediator queryMediator)
    : Controller
{
    /// <summary>The seller invitations, newest first; <c>state</c> keeps those in one state.</summary>
    [HttpGet("")]
    [ProducesResponseType<PaginatedOutput<SellerInvitationQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<PaginatedOutput<SellerInvitationQueryOutput>>(StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<PaginatedOutput<SellerInvitationQueryOutput>>> List(
        [FromQuery] ListSellerInvitationsQuery query) =>
        (await queryMediator.ExecutePaginatedQueryAsync<ListSellerInvitationsQuery, SellerInvitationQueryOutput>(query,
            HttpContext.RequestAborted)).ToActionResult(statusMap: SellerInvitationMessageMap.StatusCodes);

    /// <summary>
    ///     Invites an address to create a seller: Heimdall sends it a registration invitation to Moneta's scope, and
    ///     Moneta emails it the invitation's link, valid for 7 days. 409 when the address has an open invitation; 503,
    ///     with nothing recorded, when Heimdall is unavailable or refuses Moneta's application.
    /// </summary>
    [HttpPost("")]
    [ProducesResponseType<DataOutput<SellerInvitationCommandOutput>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<SellerInvitationCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<SellerInvitationCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<SellerInvitationCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<SellerInvitationCommandOutput?>>> Invite(
        [FromBody] InviteSellerCommand command)
    {
        command.ActingIdentityId = HttpContext.GetUser<MonetaCaller>()!.Id;

        return (await commandMediator.ExecuteCommandAsync<InviteSellerCommand, SellerInvitationCommandOutput>(command))
            .ToActionResult(statusMap: SellerInvitationMessageMap.StatusCodes);
    }

    /// <summary>Revokes an open invitation: its link stops working at once. 409 says when it was used, revoked or expired.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType<DataOutput<SellerInvitationCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SellerInvitationCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<SellerInvitationCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<SellerInvitationCommandOutput?>>> Revoke(Guid id) =>
        (await commandMediator.ExecuteCommandAsync<RevokeSellerInvitationCommand, SellerInvitationCommandOutput>(
            new RevokeSellerInvitationCommand { InvitationId = id }))
        .ToActionResult(statusMap: SellerInvitationMessageMap.StatusCodes);
}
