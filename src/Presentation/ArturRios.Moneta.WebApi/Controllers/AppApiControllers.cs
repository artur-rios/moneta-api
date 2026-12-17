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
using Microsoft.AspNetCore.Mvc.ModelBinding;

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
public class AppCheckoutsController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    /// <summary>
    ///     A checkout of the key's seller (FR-CK-21), in the view opening it answers with; an Open or Failed checkout past
    ///     its expiry reads as Expired. 404 for any other.
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<AppCheckoutView>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<AppCheckoutView?>>> Get(Guid id) =>
        (await queryMediator.ExecuteQueryAsync<GetAppCheckoutQuery, AppCheckoutQueryOutput>(
            new GetAppCheckoutQuery { IntegrationId = HttpContext.GetUser<MonetaCaller>()!.Id, CheckoutId = id },
            HttpContext.RequestAborted))
        .Select(output => output.Checkout)
        .ToActionResult(statusMap: CheckoutMessageMap.StatusCodes);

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
public class AppCustomersController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    private Guid IntegrationId => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>
    ///     Creates a customer of the key's seller (UC-40): 201 with the Customer. 400 naming an invalid email, name,
    ///     billing country, tax number (a CPF or CNPJ for Brazil) or a reference over 200 characters; 409 when a customer of
    ///     the seller already has the email, in any case. Takes an <c>Idempotency-Key</c>.
    /// </summary>
    [HttpPost]
    [Idempotent]
    [ProducesResponseType<DataOutput<AppCustomerView>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<AppCustomerView>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<AppCustomerView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<AppCustomerView>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<AppCustomerView>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<AppCustomerView?>>> Create([FromBody] CreateAppCustomerCommand command)
    {
        command.IntegrationId = IntegrationId;

        return (await commandMediator.ExecuteCommandAsync<CreateAppCustomerCommand, AppCustomerCommandOutput>(command))
            .Select(output => output.Customer)
            .ToActionResult(statusMap: AppCustomerMessages.StatusCodes);
    }

    /// <summary>
    ///     The key's seller's customers with this <c>email</c> (ignoring case) or <c>reference</c>; 400 when neither is
    ///     given (UC-40).
    /// </summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<IReadOnlyList<AppCustomerView>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<IReadOnlyList<AppCustomerView>>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<IReadOnlyList<AppCustomerView>>>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<DataOutput<IReadOnlyList<AppCustomerView>?>>> Find([FromQuery] string? email,
        [FromQuery] string? reference) =>
        (await queryMediator.ExecuteQueryAsync<FindAppCustomersQuery, AppCustomersQueryOutput>(
            new FindAppCustomersQuery { IntegrationId = IntegrationId, Email = email, Reference = reference },
            HttpContext.RequestAborted))
        .Select(output => output.Customers)
        .ToActionResult(statusMap: AppCustomerMessages.StatusCodes);

    /// <summary>
    ///     A customer of the key's seller, with their <c>subscriptions</c>, <c>bills</c> and <c>payments</c> (UC-40); 404
    ///     for any other.
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<DataOutput<AppCustomerRecordsView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<AppCustomerRecordsView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<AppCustomerRecordsView>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<AppCustomerRecordsView?>>> Get(Guid id) =>
        (await queryMediator.ExecuteQueryAsync<GetAppCustomerQuery, AppCustomerQueryOutput>(
            new GetAppCustomerQuery { IntegrationId = IntegrationId, CustomerId = id }, HttpContext.RequestAborted))
        .Select(output => output.Customer)
        .ToActionResult(statusMap: AppCustomerMessages.StatusCodes);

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

/// <summary>
///     UC-28: the app reads a subscription of its seller (§5.9) and changes it: its price or seats, and its coupon
///     (FR-CP-07). Every changing request takes an <c>Idempotency-Key</c>; a repeat within 24 hours returns the first
///     answer (AF-06).
/// </summary>
[Route("api/v1/subscriptions")]
[RoleRequirement((int)CallerKind.App)]
public class AppSubscriptionsController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    private Guid IntegrationId => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>
    ///     A subscription of the key's seller, with whether it gives access (FR-EV-13); 404 for any other.
    /// </summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<AppSubscriptionView?>>> Get(Guid id) =>
        (await queryMediator.ExecuteQueryAsync<GetAppSubscriptionQuery, AppSubscriptionQueryOutput>(
            new GetAppSubscriptionQuery { IntegrationId = IntegrationId, SubscriptionId = id },
            HttpContext.RequestAborted))
        .Select(output => output.Subscription)
        .ToActionResult(statusMap: AppSubscriptionMessages.StatusCodes);

    /// <summary>
    ///     Moves a subscription to another price or number of seats: an increase is charged on its default card and
    ///     applies at once (200), or once a pending charge is confirmed (202); a decrease shows in
    ///     <c>scheduledPriceId</c> and <c>scheduledQuantity</c> until the renewal (200). 400 for a quantity the price does
    ///     not allow or nothing asked; 402 when the card is declined or there is none, and nothing changed; 404 for a
    ///     subscription or price of no app's seller; 409 for a suspended or canceled subscription, or a change awaiting its
    ///     payment; 422 for a price that cannot be chosen, or a key used for another request.
    /// </summary>
    [HttpPost("{id:guid}/change")]
    [Idempotent]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<DataOutput<AppSubscriptionView?>>> Change(Guid id,
        [FromBody] ChangeAppSubscriptionCommand command)
    {
        command.SubscriptionId = id;
        command.IntegrationId = IntegrationId;

        return (await commandMediator.ExecuteCommandAsync<ChangeAppSubscriptionCommand,
                SubscriptionChangeCommandOutput>(command))
            .Select(output => output.Subscription)
            .ToActionResult(statusMap: SubscriptionChangeMessages.StatusCodes);
    }

    /// <summary>
    ///     Cancels a subscription at the end of its period (<c>timing</c> <c>AtPeriodEnd</c>, the default) or at once
    ///     (<c>Immediately</c>, its open bills voided); a suspended one is canceled at once. Your app is sent
    ///     <c>subscription.updated</c> or <c>subscription.canceled</c>. 404 for a subscription of another seller; 409 for
    ///     one already canceled, or one whose payment is being confirmed (UC-29).
    /// </summary>
    [HttpPost("{id:guid}/cancel")]
    [Idempotent]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<DataOutput<AppSubscriptionView?>>> Cancel(Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelAppSubscriptionCommand? command)
    {
        command ??= new CancelAppSubscriptionCommand();
        command.SubscriptionId = id;
        command.IntegrationId = IntegrationId;

        return (await commandMediator.ExecuteCommandAsync<CancelAppSubscriptionCommand,
                SubscriptionChangeCommandOutput>(command))
            .Select(output => output.Subscription)
            .ToActionResult(statusMap: SubscriptionChangeMessages.StatusCodes);
    }

    /// <summary>
    ///     Undoes a cancellation at the end of the period, until the period ends; your app is sent
    ///     <c>subscription.updated</c>. 404 for a subscription of another seller; 409 when there is none to undo, or
    ///     the subscription is canceled (UC-29 step 5).
    /// </summary>
    [HttpPost("{id:guid}/uncancel")]
    [Idempotent]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<DataOutput<AppSubscriptionView?>>> Uncancel(Guid id) =>
        (await commandMediator.ExecuteCommandAsync<UncancelAppSubscriptionCommand, SubscriptionChangeCommandOutput>(
            new UncancelAppSubscriptionCommand { SubscriptionId = id, IntegrationId = IntegrationId }))
        .Select(output => output.Subscription)
        .ToActionResult(statusMap: SubscriptionChangeMessages.StatusCodes);

    /// <summary>
    ///     Sets the subscription's coupon, replacing any other, from its next bill (FR-CP-07). 400 names why the coupon
    ///     cannot apply: unknown, archived, expired, used up, not for the product, or in another currency (AF-03).
    /// </summary>
    [HttpPut("{id:guid}/coupon")]
    [Idempotent]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<DataOutput<AppSubscriptionView?>>> SetCoupon(Guid id,
        [FromBody] SetAppSubscriptionCouponCommand command)
    {
        command.SubscriptionId = id;
        command.IntegrationId = IntegrationId;

        return (await commandMediator.ExecuteCommandAsync<SetAppSubscriptionCouponCommand,
                SubscriptionChangeCommandOutput>(command))
            .Select(output => output.Subscription)
            .ToActionResult(statusMap: SubscriptionChangeMessages.StatusCodes);
    }

    /// <summary>Takes the subscription's coupon off, from its next bill (FR-CP-07).</summary>
    [HttpDelete("{id:guid}/coupon")]
    [Idempotent]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<AppSubscriptionView>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<DataOutput<AppSubscriptionView?>>> RemoveCoupon(Guid id) =>
        (await commandMediator.ExecuteCommandAsync<RemoveAppSubscriptionCouponCommand,
            SubscriptionChangeCommandOutput>(new RemoveAppSubscriptionCouponCommand
            {
                SubscriptionId = id,
                IntegrationId = IntegrationId
            }))
        .Select(output => output.Subscription)
        .ToActionResult(statusMap: SubscriptionChangeMessages.StatusCodes);
}
