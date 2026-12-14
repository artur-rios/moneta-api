using ArturRios.Mediator.Command;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Messages;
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
