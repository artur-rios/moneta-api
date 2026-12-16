using ArturRios.Mediator.Command;
using ArturRios.Mediator.Query;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.RateLimiting;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     An overdue bill's page (UC-30), which the pay link in the customer's email opens: anyone holding the link reads
///     the bill and pays it by card, without signing in, as a checkout is paid (FR-SB-17). It shows nothing of the
///     customer, and never their saved cards. 404 for a link no subscription bill has.
/// </summary>
[Route("api/bills/{id:guid}")]
[AllowAnonymous]
[EnableRateLimiting(RateLimitingConfiguration.AnonymousAddressPolicy)]
public class BillPageController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    /// <summary>The bill: what it is for, its lines, its total, and whether it can still be paid (AF-01, AF-02).</summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<BillPageQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<BillPageQueryOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<BillPageQueryOutput?>>> Get(Guid id) =>
        (await queryMediator.ExecuteQueryAsync<GetBillPageQuery, BillPageQueryOutput>(
            new GetBillPageQuery { BillId = id }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: BillPaymentMessages.StatusCodes);

    /// <summary>
    ///     Loads the card fields from the first card account of the seller's order that has not failed this bill. 403
    ///     when the seller cannot take payments; 409 for a bill paid, void or not overdue, one whose payment is being
    ///     confirmed, or no card account in its currency; 503 when no company can show its fields.
    /// </summary>
    [HttpPost("card-entry")]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public Task<ActionResult<DataOutput<BillPageCommandOutput?>>> PrepareCardEntry(Guid id) =>
        Run(id, new PrepareBillCardEntryCommand());

    /// <summary>
    ///     Pays with the card the fields gave. 200 when paid, the subscription Active again; 202 while the bank asks the
    ///     customer to confirm (with the step for the widget) or the company has not settled; 402 when the card was
    ///     declined, and another may be tried; 503 when the company did not act, and the fields are loaded again.
    /// </summary>
    [HttpPost("payments")]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public Task<ActionResult<DataOutput<BillPageCommandOutput?>>> Pay(Guid id, [FromBody] PayBillCommand command) =>
        Run(id, command);

    /// <summary>Reads the payment again once the customer is back from their bank's step: 200 when paid, 202 while not.</summary>
    [HttpPost("refresh")]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<DataOutput<BillPageCommandOutput?>>> Refresh(Guid id) =>
        Run(id, new RefreshBillCommand());

    private async Task<ActionResult<DataOutput<BillPageCommandOutput?>>> Run<TCommand>(Guid id, TCommand command)
        where TCommand : BillPageCommand
    {
        command.BillId = id;

        return (await commandMediator.ExecuteCommandAsync<TCommand, BillPageCommandOutput>(command,
                HttpContext.RequestAborted))
            .ToActionResult(statusMap: BillPaymentMessages.StatusCodes);
    }
}
