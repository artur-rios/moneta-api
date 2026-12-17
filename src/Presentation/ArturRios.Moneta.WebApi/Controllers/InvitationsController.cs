using System.Globalization;
using ArturRios.Mediator.Command;
using ArturRios.Mediator.Query;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.RateLimiting;
using ArturRios.Moneta.WebApi.RateLimiting;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using ArturRios.Util.WebApi.Security.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     The invitation links (UC-02): anyone holding a link reads what it invites to, and the person it was sent to,
///     signed in, accepts it.
/// </summary>
[Route("api/invitations")]
public class InvitationsController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    /// <summary>
    ///     What the link invites to, and the address it was sent to. 404 for a link no invitation has; 409 saying which
    ///     when it was used, revoked or has expired.
    /// </summary>
    [HttpGet("{token}")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfiguration.AnonymousAddressPolicy)]
    [ProducesResponseType<DataOutput<InvitationQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<InvitationQueryOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<InvitationQueryOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<InvitationQueryOutput?>>> Get(string token) =>
        (await queryMediator.ExecuteQueryAsync<GetInvitationQuery, InvitationQueryOutput>(
            new GetInvitationQuery { Token = token }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: InvitationMessageMap.StatusCodes);

    /// <summary>
    ///     Accepts an invitation sent to the signed-in person's Heimdall email. A seller invitation creates the seller, with
    ///     them as its first Owner, from the name and country sent; a member invitation makes them a member of its seller in
    ///     its role, and needs no body fields. 403 when it was sent to another address; 409 when it was used, revoked or
    ///     has expired, or they are already a member; 503 when Heimdall could not confirm the address.
    /// </summary>
    [HttpPost("{token}/accept")]
    [RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
    [ProducesResponseType<DataOutput<SellerMembershipCommandOutput>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<SellerMembershipCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<SellerMembershipCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<SellerMembershipCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<SellerMembershipCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<SellerMembershipCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<SellerMembershipCommandOutput?>>> Accept(string token,
        [FromBody] AcceptSellerInvitationCommand command)
    {
        command.Token = token;
        command.ActingIdentityId = HttpContext.GetUser<MonetaCaller>()!.Id;
        command.AccessToken = BearerToken(Request);

        return (await commandMediator.ExecuteCommandAsync<AcceptSellerInvitationCommand, SellerMembershipCommandOutput>(
            command)).ToActionResult(statusMap: InvitationMessageMap.StatusCodes);
    }

    /// <summary>
    ///     Creates the invitee's account in Moneta's scope, for the invitation's address, and signs them in (FR-AU-14):
    ///     answers as <c>POST /api/auth/sign-in</c> does, a two-step challenge included. The invitation stays open, to be
    ///     accepted next. 400 with Heimdall's messages for a name or password it refuses; 404 for a link no invitation
    ///     has; 409 when it was used, revoked or has expired, when the address already has an account ("Sign in
    ///     instead."), or when Heimdall no longer accepts the invitation; 429 with <c>Retry-After</c> when the caller's
    ///     address or the invitation tried too often; 503 when Heimdall cannot register anyone now.
    /// </summary>
    [HttpPost("{token}/account")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfiguration.AnonymousAddressPolicy)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<SignInCommandOutput?>>> CreateAccount(string token,
        [FromBody] CreateInvitationAccountCommand command, [FromServices] ITargetRateLimiter limiter)
    {
        command.Token = token;

        var output =
            await commandMediator.ExecuteCommandAsync<CreateInvitationAccountCommand, SignInCommandOutput>(command);

        if (output.Errors.Contains(InvitationAccountMessages.TooManyAttempts))
        {
            Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(limiter.Window.TotalSeconds))
                .ToString(CultureInfo.InvariantCulture);
        }

        return output.ToActionResult(statusMap: InvitationAccountMessageMap.StatusCodes);
    }

    /// <summary>The bearer token the request was authenticated with.</summary>
    internal static string BearerToken(HttpRequest request)
    {
        var header = request.Headers.Authorization.ToString();

        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header["Bearer ".Length..].Trim() : string.Empty;
    }
}
