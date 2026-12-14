using ArturRios.Mediator.Command;
using ArturRios.Mediator.Query;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.AppApi;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using ArturRios.Util.WebApi.Security.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     The App API's catalogue (FR-CT-10): the seller's products and prices that are not archived, for its apps to
///     open checkouts with. A suspended seller's apps are refused (FR-PL-12).
/// </summary>
[Route("api/v1/products")]
[RoleRequirement((int)CallerKind.App)]
public class AppProductsController(QueryMediator queryMediator) : Controller
{
    /// <summary>Each product not archived, oldest first, with its prices not archived and one amount per currency.</summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<IReadOnlyList<AppProductView>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<IReadOnlyList<AppProductView>>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<IReadOnlyList<AppProductView>>>(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<DataOutput<IReadOnlyList<AppProductView>?>>> List() =>
        (await queryMediator.ExecuteQueryAsync<ListAppProductsQuery, AppProductsQueryOutput>(
            new ListAppProductsQuery { IntegrationId = HttpContext.GetUser<MonetaCaller>()!.Id },
            HttpContext.RequestAborted))
        .Select(output => output.Products)
        .ToActionResult(statusMap: AppMessages.StatusCodes);
}

/// <summary>Checkouts, opened by the seller's apps (UC-19) and canceled by them (UC-25).</summary>
[Route("api/v1/checkouts")]
[RoleRequirement((int)CallerKind.App)]
public class AppCheckoutsController(CommandMediator commandMediator) : Controller
{
    /// <summary>
    ///     Opens a checkout for one price: 201 with the checkout and the address of its page, to send the customer to.
    ///     400 names each invalid field or the coupon's reason; 404 for a price or customer of no checkout's seller; 409
    ///     for an archived product or price; 422 for an <c>Idempotency-Key</c> already used for another request. A repeat
    ///     with the same key within 24 hours returns the first checkout.
    /// </summary>
    [HttpPost]
    [Idempotent]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<DataOutput<AppCheckoutView?>>> Open([FromBody] OpenCheckoutCommand command)
    {
        command.IntegrationId = HttpContext.GetUser<MonetaCaller>()!.Id;

        return (await commandMediator.ExecuteCommandAsync<OpenCheckoutCommand, CheckoutCommandOutput>(command))
            .Select(output => output.Checkout)
            .ToActionResult(statusMap: CheckoutMessageMap.StatusCodes);
    }

    /// <summary>
    ///     Cancels a checkout of the key's seller that is not paid and not past its expiry (UC-25): 200 with the canceled
    ///     checkout, whose apps are sent <c>checkout.canceled</c>. 404 for a checkout of no checkout's seller; 409 for one
    ///     already Paid, Expired or Canceled, past its expiry, settling a payment, or changed meanwhile. A repeat with the
    ///     same <c>Idempotency-Key</c> within 24 hours returns the first answer.
    /// </summary>
    [HttpPost("{id:guid}/cancel")]
    [Idempotent]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<DataOutput<AppCheckoutView?>>> Cancel(Guid id) =>
        (await commandMediator.ExecuteCommandAsync<CancelCheckoutCommand, CheckoutCommandOutput>(
            new CancelCheckoutCommand { CheckoutId = id, IntegrationId = HttpContext.GetUser<MonetaCaller>()!.Id }))
        .Select(output => output.Checkout)
        .ToActionResult(statusMap: CheckoutMessageMap.StatusCodes);
}

/// <summary>The seller's customers, for its apps: a session link opens a customer's area (UC-37).</summary>
[Route("api/v1/customers")]
[RoleRequirement((int)CallerKind.App)]
public class AppCustomersController(CommandMediator commandMediator) : Controller
{
    /// <summary>
    ///     A session link for a customer of the key's seller (FR-CA-01): 201 with the address that opens their customer
    ///     area once, within 15 minutes, and when it stops working. <c>returnUrl</c>, an absolute <c>https</c> address,
    ///     is where the area links back to (FR-CA-07). 400 for any other return address; 404 for a customer of no
    ///     customer's seller. Each request makes a new link: the address is never stored, so it cannot be repeated.
    /// </summary>
    [HttpPost("{id:guid}/session-links")]
    [ProducesResponseType<DataOutput<AppSessionLinkView>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<AppSessionLinkView>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<AppSessionLinkView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<AppSessionLinkView>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<AppSessionLinkView>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<AppSessionLinkView?>>> CreateSessionLink(Guid id,
        [FromBody] CreateSessionLinkCommand command)
    {
        command.CustomerId = id;
        command.IntegrationId = HttpContext.GetUser<MonetaCaller>()!.Id;

        return (await commandMediator.ExecuteCommandAsync<CreateSessionLinkCommand, SessionLinkCommandOutput>(command))
            .Select(output => output.Link)
            .ToActionResult(statusMap: CustomerAreaMessageMap.StatusCodes);
    }
}
