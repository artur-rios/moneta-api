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
    [ProducesResponseType<DataOutput<MembersQueryOutput>>(StatusCodes.Status403Forbidden)]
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

    /// <summary>
    ///     Gives a member another role: Owner, Admin or Viewer. Owners only. 409 when it would leave the seller without an
    ///     Owner; 404 for a member the seller does not have; 403 while the seller is suspended.
    /// </summary>
    [HttpPut("members/{id:guid}/role")]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<MemberCommandOutput?>>> ChangeRole(Guid sellerId, Guid id,
        [FromBody] ChangeMemberRoleCommand command)
    {
        command.SellerId = sellerId;
        command.MemberId = id;
        command.ActingIdentityId = Caller;

        return (await commandMediator.ExecuteCommandAsync<ChangeMemberRoleCommand, MemberCommandOutput>(command))
            .ToActionResult(statusMap: MemberMessageMap.StatusCodes);
    }

    /// <summary>
    ///     Removes a member, who can then do nothing more in the seller. Owners only. 409 when it would leave the seller
    ///     without an Owner; 404 for a member the seller does not have; 403 while the seller is suspended.
    /// </summary>
    [HttpDelete("members/{id:guid}")]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<MemberCommandOutput?>>> Remove(Guid sellerId, Guid id) =>
        (await commandMediator.ExecuteCommandAsync<RemoveMemberCommand, MemberCommandOutput>(
            new RemoveMemberCommand { SellerId = sellerId, MemberId = id, ActingIdentityId = Caller }))
        .ToActionResult(statusMap: MemberMessageMap.StatusCodes);

    /// <summary>
    ///     The caller leaves the seller, whatever their role, even while it is suspended. 409 when they are its last Owner.
    /// </summary>
    [HttpPost("leave")]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<MemberCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<MemberCommandOutput?>>> Leave(Guid sellerId) =>
        (await commandMediator.ExecuteCommandAsync<LeaveSellerCommand, MemberCommandOutput>(
            new LeaveSellerCommand { SellerId = sellerId, ActingIdentityId = Caller }))
        .ToActionResult(statusMap: MemberMessageMap.StatusCodes);
}
