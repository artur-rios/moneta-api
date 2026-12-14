using System.Globalization;
using ArturRios.Mediator.Command;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.RateLimiting;
using ArturRios.Moneta.WebApi.AppApi;
using ArturRios.Moneta.WebApi.RateLimiting;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     The customer area (§5.8): a customer reaches it through a session link, without a password (BR-45), and its
///     session reaches that customer's records alone (FR-AU-12).
/// </summary>
[Route("api/customer-area")]
public class CustomerAreaController(CommandMediator commandMediator) : Controller
{
    /// <summary>
    ///     Emails a sign-in link to a customer of the seller who asks with their email (FR-CA-02): 202 whether or not the
    ///     email is a customer's, and nothing sent when it is not. 400 for an invalid address; 429 when the email, or
    ///     the caller's address, asked too often, with <c>Retry-After</c>.
    /// </summary>
    [HttpPost("{sellerId:guid}/links")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfiguration.AnonymousAddressPolicy)]
    [ProducesResponseType<DataOutput<object>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<object>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<object>>(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<DataOutput<object?>>> RequestLink(Guid sellerId,
        [FromBody] RequestSessionLinkCommand command, [FromServices] ITargetRateLimiter limiter)
    {
        command.SellerId = sellerId;

        var output =
            await commandMediator.ExecuteCommandAsync<RequestSessionLinkCommand, SessionLinkCommandOutput>(command);

        if (output.Errors.Contains(CustomerAreaMessages.TooManyRequests))
        {
            Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(limiter.Window.TotalSeconds))
                .ToString(CultureInfo.InvariantCulture);
        }

        return output.Select(_ => (object?)null).ToActionResult(statusMap: CustomerAreaMessageMap.StatusCodes);
    }

    /// <summary>
    ///     Opens a customer session from a session link's token (FR-CA-03, FR-AU-10): 201 with the session's token, the
    ///     customer, their seller and the app's return address. 410 for a link used, expired or unknown, alike.
    /// </summary>
    [HttpPost("sessions")]
    [AllowAnonymous]
    [EnableRateLimiting(RateLimitingConfiguration.AnonymousAddressPolicy)]
    [ProducesResponseType<DataOutput<CustomerSessionView>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<CustomerSessionView>>(StatusCodes.Status410Gone)]
    public async Task<ActionResult<DataOutput<CustomerSessionView?>>> OpenSession(
        [FromBody] OpenCustomerSessionCommand command) =>
        (await commandMediator.ExecuteCommandAsync<OpenCustomerSessionCommand, CustomerSessionCommandOutput>(command))
        .Select(output => output.Session)
        .ToActionResult(statusMap: CustomerAreaMessageMap.StatusCodes);
}
