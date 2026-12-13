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
///     A seller's members (UC-04, FR-MB-01 to FR-MB-04). Only its members reach it, and the platform admin only as one of
///     them; another seller is answered as if it did not exist. Every member reads the team; its Owners invite and revoke.
///     A suspended seller is read-only.
/// </summary>
[Route("api/sellers/{sellerId:guid}")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class SellerMembersController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    private Guid Caller => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>The seller's members, by name, with their emails and roles, and its open member invitations.</summary>
    [HttpGet("members")]
    [ProducesResponseType<DataOutput<MembersQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<MembersQueryOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<MembersQueryOutput?>>> List(Guid sellerId) =>
        (await queryMediator.ExecuteQueryAsync<ListMembersQuery, MembersQueryOutput>(
            new ListMembersQuery { SellerId = sellerId, IdentityId = Caller }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: MemberMessageMap.StatusCodes);

    /// <summary>
    ///     Invites an address to join the seller as an Owner, Admin or Viewer: Heimdall sends it a registration invitation to
    ///     Moneta's scope, and Moneta emails it the invitation's link, valid for 7 days. Owners only. 409 when the address is
    ///     already a member or has an open invitation; 503, with nothing recorded, when Heimdall does not send it.
    /// </summary>
    [HttpPost("member-invitations")]
    [ProducesResponseType<DataOutput<MemberInvitationCommandOutput>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<MemberInvitationCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<MemberInvitationCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<MemberInvitationCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<MemberInvitationCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<MemberInvitationCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<MemberInvitationCommandOutput?>>> Invite(Guid sellerId,
        [FromBody] InviteMemberCommand command)
    {
        command.SellerId = sellerId;
        command.ActingIdentityId = Caller;

        return (await commandMediator.ExecuteCommandAsync<InviteMemberCommand, MemberInvitationCommandOutput>(command))
            .ToActionResult(statusMap: MemberMessageMap.StatusCodes);
    }

    /// <summary>
    ///     Revokes an open member invitation: its link stops working at once. Owners only. 409 says when it was used,
    ///     revoked or expired.
    /// </summary>
    [HttpDelete("member-invitations/{id:guid}")]
    [ProducesResponseType<DataOutput<MemberInvitationCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<MemberInvitationCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<MemberInvitationCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<MemberInvitationCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<MemberInvitationCommandOutput?>>> Revoke(Guid sellerId, Guid id) =>
        (await commandMediator.ExecuteCommandAsync<RevokeMemberInvitationCommand, MemberInvitationCommandOutput>(
            new RevokeMemberInvitationCommand { SellerId = sellerId, InvitationId = id, ActingIdentityId = Caller }))
        .ToActionResult(statusMap: MemberMessageMap.StatusCodes);
}
