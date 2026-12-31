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
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     The checkout page (UC-20): anyone holding a checkout's address reads and pays it, without signing in (FR-AU-13).
///     Each answer carries the page as it now stands. 404 for an address no checkout has; 409 for a checkout that can no
///     longer be paid.
/// </summary>
[Route("api/checkouts/{id:guid}")]
[AllowAnonymous]
[EnableRateLimiting(RateLimitingConfiguration.AnonymousAddressPolicy)]
public class CheckoutPageController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    /// <summary>The product, the price, the quantity, the discount and the total, and what the customer may do next.</summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<CheckoutPageQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CheckoutPageQueryOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<CheckoutPageQueryOutput?>>> Get(Guid id) =>
        (await queryMediator.ExecuteQueryAsync<GetCheckoutPageQuery, CheckoutPageQueryOutput>(
            new GetCheckoutPageQuery { CheckoutId = id }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: CheckoutPageMessageMap.StatusCodes);

    /// <summary>
    ///     The customer's email, name, billing country and, in Brazil, CPF or CNPJ: the country sets the currency, BRL in
    ///     Brazil and USD elsewhere. An email the app gave cannot change (400, FR-CK-36). On a checkout opened without
    ///     one, an email that is already a customer's is sent a code, and the page shows <c>emailCodeSent</c>; giving the
    ///     details again sends a new code (FR-CK-37). 400 names each invalid field; 409 when the price has no amount in
    ///     that currency; 429, with <c>Retry-After</c>, when too many codes went to the email.
    /// </summary>
    [HttpPut("customer")]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status429TooManyRequests)]
    public async Task<ActionResult<DataOutput<CheckoutPageCommandOutput?>>> SetCustomer(Guid id,
        [FromBody] SetCheckoutCustomerCommand command, [FromServices] ITargetRateLimiter limiter)
    {
        command.CheckoutId = id;

        var output = await commandMediator.ExecuteCommandAsync<SetCheckoutCustomerCommand, CheckoutPageCommandOutput>(
            command, HttpContext.RequestAborted);

        if (output.Errors.Contains(CheckoutPageMessages.TooManyCodes))
        {
            Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(limiter.Window.TotalSeconds))
                .ToString(CultureInfo.InvariantCulture);
        }

        return output.ToActionResult(statusMap: CheckoutPageMessageMap.StatusCodes);
    }

    /// <summary>
    ///     The code sent to a customer's email (FR-CK-37): 200 once confirmed, after which a payment may join that
    ///     customer; 400 for a wrong code, with the tries left in <c>emailCodeTriesLeft</c>, or one that no longer
    ///     works (expired, its tries used up, or none sent), for which the details are given again.
    /// </summary>
    [HttpPost("email-code")]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<DataOutput<CheckoutPageCommandOutput?>>> ConfirmEmail(Guid id,
        [FromBody] ConfirmCheckoutEmailCommand command) =>
        Run<ConfirmCheckoutEmailCommand>(id, command);

    /// <summary>A coupon code the customer typed, when the seller allows it: 403 otherwise; 400 with the coupon's reason.</summary>
    [HttpPut("coupon")]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<DataOutput<CheckoutPageCommandOutput?>>> ApplyCoupon(Guid id,
        [FromBody] ApplyCheckoutCouponCommand command) =>
        Run<ApplyCheckoutCouponCommand>(id, command);

    /// <summary>Takes the coupon off.</summary>
    [HttpDelete("coupon")]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status409Conflict)]
    public Task<ActionResult<DataOutput<CheckoutPageCommandOutput?>>> RemoveCoupon(Guid id) =>
        Run<RemoveCheckoutCouponCommand>(id, new RemoveCheckoutCouponCommand());

    /// <summary>
    ///     The card fields of the company that takes the payment: its name, which picks the widget, its public key and
    ///     options, and whether the card is paid with, saved, or both. 403 when the seller cannot take payments; 409 before
    ///     the customer's details, when no card account takes the currency or nothing is due; 503 when the company cannot
    ///     be reached.
    /// </summary>
    [HttpPost("card-entry")]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public Task<ActionResult<DataOutput<CheckoutPageCommandOutput?>>> PrepareCardEntry(Guid id) =>
        Run<PrepareCardEntryCommand>(id, new PrepareCardEntryCommand());

    /// <summary>
    ///     Pays with the card the fields gave, or, with <c>method</c> set to <c>ManualPix</c>, starts a manual Pix payment.
    ///     By card: 200 when paid; 202 while the bank asks the customer to confirm (with the step for the widget) or
    ///     the company has not settled; 402 when the card was declined, or a card issued in Brazil was used on a USD
    ///     checkout; 503 when the company did not act. A declined checkout may be tried again with new card fields
    ///     until it expires. By manual Pix: 202, and <c>checkout.manualPix</c> has the Pix code to show as a QR code
    ///     and as text to copy; the checkout is Processing until a member of the seller confirms the payment (Paid) or
    ///     rejects it (Failed, with the failure code <c>manual_pix_rejected</c>, and it may be paid again). 409 when
    ///     <c>checkout.manualPixOffered</c> is false, or for a method that is not taken yet; 403 when the seller cannot
    ///     take payments.
    /// </summary>
    [HttpPost("payments")]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public Task<ActionResult<DataOutput<CheckoutPageCommandOutput?>>> Pay(Guid id,
        [FromBody] PayCheckoutCommand command) =>
        Run<PayCheckoutCommand>(id, command);

    /// <summary>Reads the payment again once the customer is back from their bank's step: 200 when paid, 202 while not.</summary>
    [HttpPost("refresh")]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType<DataOutput<CheckoutPageCommandOutput>>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<DataOutput<CheckoutPageCommandOutput?>>> Refresh(Guid id) =>
        Run<RefreshCheckoutCommand>(id, new RefreshCheckoutCommand());

    private async Task<ActionResult<DataOutput<CheckoutPageCommandOutput?>>> Run<TCommand>(Guid id, TCommand command)
        where TCommand : CheckoutPageCommand
    {
        command.CheckoutId = id;

        return (await commandMediator.ExecuteCommandAsync<TCommand, CheckoutPageCommandOutput>(command,
                HttpContext.RequestAborted))
            .ToActionResult(statusMap: CheckoutPageMessageMap.StatusCodes);
    }
}
