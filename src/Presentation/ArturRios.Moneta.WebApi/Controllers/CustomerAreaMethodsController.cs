using ArturRios.Mediator.Command;
using ArturRios.Mediator.Query;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Customers;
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
///     UC-31: a customer session adds a card for one of its subscriptions, typed into the payment company's own fields,
///     and chooses each subscription's default and backup methods (§5.8). Its own customer's records alone (FR-AU-12):
///     another customer's subscription, card or setup is a 404 (AF-06), and a session that has ended a 401 (AF-07).
/// </summary>
[Route("api/customer-area")]
[RoleRequirement((int)CallerKind.Customer)]
public class CustomerAreaMethodsController(QueryMediator queryMediator, CommandMediator commandMediator) : Controller
{
    private MonetaCaller Caller => HttpContext.GetUser<MonetaCaller>()!;

    private Guid CustomerId => Caller.CustomerId!.Value;

    /// <summary>The customer's saved payment methods, newest first, with whether each can still be charged (FR-PM-04).</summary>
    [HttpGet("payment-methods")]
    [ProducesResponseType<DataOutput<IReadOnlyList<CustomerMethodView>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<IReadOnlyList<CustomerMethodView>>>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<DataOutput<IReadOnlyList<CustomerMethodView>?>>> Methods() =>
        (await queryMediator.ExecuteQueryAsync<ListCustomerMethodsQuery, CustomerMethodsQueryOutput>(
            new ListCustomerMethodsQuery { CustomerId = CustomerId }, HttpContext.RequestAborted))
        .Select(output => output.Methods)
        .ToActionResult(statusMap: PaymentMethodMessages.StatusCodes);

    /// <summary>
    ///     Starts adding a card for a subscription, in its currency, and loads the card fields from the first card
    ///     account of the seller's order (steps 1 and 2). 409 for a canceled subscription or no card account in its
    ///     currency; 503 when no company can show its fields.
    /// </summary>
    [HttpPost("payment-methods/setups")]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public Task<ActionResult<DataOutput<MethodSetupCommandOutput?>>> StartSetup(
        [FromBody] StartMethodSetupCommand command) => Run(command);

    /// <summary>The card fields again, from the next account of the order when one failed (AF-01).</summary>
    [HttpPost("payment-methods/setups/{id:guid}/card-entry")]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public Task<ActionResult<DataOutput<MethodSetupCommandOutput?>>> PrepareCardEntry(Guid id) =>
        Run(new PrepareSetupCardEntryCommand { SetupId = id });

    /// <summary>
    ///     Saves the card the fields gave (step 5). 200 when saved; 202 while the bank asks the customer to confirm, with
    ///     the step for the widget, or the company has not confirmed; 402 when declined, or for a card issued in Brazil on
    ///     a subscription in another currency (AF-02, AF-08); 503 when the company did not act, and the fields are loaded
    ///     again.
    /// </summary>
    [HttpPost("payment-methods")]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public Task<ActionResult<DataOutput<MethodSetupCommandOutput?>>> SaveCard([FromBody] SaveCardCommand command) =>
        Run(command);

    /// <summary>Reads the card's confirmation again once the customer is back from their bank's step (AF-09).</summary>
    [HttpPost("payment-methods/setups/{id:guid}/refresh")]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType<DataOutput<MethodSetupCommandOutput>>(StatusCodes.Status404NotFound)]
    public Task<ActionResult<DataOutput<MethodSetupCommandOutput?>>> Refresh(Guid id) =>
        Run(new RefreshMethodSetupCommand { SetupId = id });

    /// <summary>
    ///     Chooses the subscription's default method and an optional backup different from it (step 6). 400 for a backup
    ///     equal to the default (AF-05), or a card that cannot pay in the subscription's currency (AF-10); 404 for another
    ///     customer's subscription or method (AF-06); 409 for a canceled subscription or a method no longer chargeable.
    /// </summary>
    /// <summary>
    ///     Removes a saved method (UC-32): it is no longer charged, at once, and its company removes it, later when it
    ///     cannot be reached (AF-02). Each subscription that charged it first now charges its backup, or has no method and
    ///     its bills are emailed to be paid; one that charged it second has no backup.
    /// </summary>
    [HttpDelete("payment-methods/{id:guid}")]
    [ProducesResponseType<DataOutput<RemovedMethodCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<RemovedMethodCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<RemovedMethodCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<RemovedMethodCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<RemovedMethodCommandOutput?>>> RemoveMethod(Guid id) =>
        (await commandMediator.ExecuteCommandAsync<RemovePaymentMethodCommand, RemovedMethodCommandOutput>(
            new RemovePaymentMethodCommand { CustomerId = CustomerId, MethodId = id }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: PaymentMethodMessages.StatusCodes);

    [HttpPut("subscriptions/{id:guid}/methods")]
    [ProducesResponseType<DataOutput<SubscriptionMethodsCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SubscriptionMethodsCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<SubscriptionMethodsCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<SubscriptionMethodsCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<SubscriptionMethodsCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<SubscriptionMethodsCommandOutput?>>> ChooseMethods(Guid id,
        [FromBody] ChooseSubscriptionMethodsCommand command)
    {
        command.SubscriptionId = id;
        command.CustomerId = CustomerId;

        return (await commandMediator.ExecuteCommandAsync<ChooseSubscriptionMethodsCommand,
                SubscriptionMethodsCommandOutput>(command, HttpContext.RequestAborted))
            .ToActionResult(statusMap: PaymentMethodMessages.StatusCodes);
    }

    private async Task<ActionResult<DataOutput<MethodSetupCommandOutput?>>> Run<TCommand>(TCommand command)
        where TCommand : CustomerMethodCommand
    {
        command.CustomerId = CustomerId;

        return (await commandMediator.ExecuteCommandAsync<TCommand, MethodSetupCommandOutput>(command,
                HttpContext.RequestAborted))
            .ToActionResult(statusMap: PaymentMethodMessages.StatusCodes);
    }
}
