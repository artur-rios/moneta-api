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
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     UC-39: what a customer session reads and changes in the customer area (§5.8), its own customer's records alone
///     (FR-AU-12). A session idle for 30 minutes, or signed out, is refused with 401 (AF-01).
/// </summary>
[Route("api/customer-area")]
[RoleRequirement((int)CallerKind.Customer)]
public class CustomerAreaRecordsController(QueryMediator queryMediator, CommandMediator commandMediator) : Controller
{
    private MonetaCaller Caller => HttpContext.GetUser<MonetaCaller>()!;

    /// <summary>The customer's subscriptions, newest first, with their next charge and payment methods (FR-CA-04).</summary>
    [HttpGet("subscriptions")]
    [ProducesResponseType<DataOutput<IReadOnlyList<CustomerSubscriptionView>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<IReadOnlyList<CustomerSubscriptionView>>>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<DataOutput<IReadOnlyList<CustomerSubscriptionView>?>>> Subscriptions() =>
        (await queryMediator.ExecuteQueryAsync<ListCustomerSubscriptionsQuery, CustomerSubscriptionsQueryOutput>(
            new ListCustomerSubscriptionsQuery { CustomerId = Caller.CustomerId!.Value }, HttpContext.RequestAborted))
        .Select(output => output.Subscriptions)
        .ToActionResult(statusMap: CustomerAreaMessageMap.StatusCodes);

    /// <summary>The customer's bills, the latest due first, with their lines and payments (FR-CA-05).</summary>
    [HttpGet("bills")]
    [ProducesResponseType<DataOutput<IReadOnlyList<CustomerBillView>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<IReadOnlyList<CustomerBillView>>>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<DataOutput<IReadOnlyList<CustomerBillView>?>>> Bills() =>
        (await queryMediator.ExecuteQueryAsync<ListCustomerBillsQuery, CustomerBillsQueryOutput>(
            new ListCustomerBillsQuery { CustomerId = Caller.CustomerId!.Value }, HttpContext.RequestAborted))
        .Select(output => output.Bills)
        .ToActionResult(statusMap: CustomerAreaMessageMap.StatusCodes);

    /// <summary>One of the customer's receipts, as of payment (UC-36 step 2, FR-CA-05).</summary>
    [HttpGet("receipts/{id:guid}")]
    [ProducesResponseType<DataOutput<CustomerReceiptView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CustomerReceiptView>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<CustomerReceiptView>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<CustomerReceiptView?>>> Receipt(Guid id) =>
        (await queryMediator.ExecuteQueryAsync<GetCustomerReceiptQuery, CustomerReceiptQueryOutput>(
            new GetCustomerReceiptQuery { CustomerId = Caller.CustomerId!.Value, ReceiptId = id },
            HttpContext.RequestAborted))
        .Select(output => output.Receipt)
        .ToActionResult(statusMap: CustomerAreaMessageMap.StatusCodes);

    /// <summary>
    ///     Refunds one of the customer's payments in full, within 7 days of it (UC-33), through the payment company that
    ///     took it, and cancels at once the subscription it paid for: 201 when the company refunded it, 202 while it
    ///     confirms. 404 for a payment of another customer; 409 for a payment 7 days old or more or paid outside a
    ///     company (ask the seller), disputed, already refunded, or whose subscription has a payment being confirmed;
    ///     422 when the company refuses; 503 when it cannot be reached and nothing was refunded.
    /// </summary>
    [HttpPost("payments/{id:guid}/refund")]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<RefundCommandOutput?>>> Refund(Guid id) =>
        (await commandMediator.ExecuteCommandAsync<RequestCustomerRefundCommand, RefundCommandOutput>(
            new RequestCustomerRefundCommand { CustomerId = Caller.CustomerId!.Value, PaymentId = id }))
        .ToActionResult(statusMap: CustomerRefundMessages.StatusCodes);

    /// <summary>
    ///     The prices one of the customer's subscriptions may move to, in its currency, the current one marked (UC-28
    ///     step 1). 404 for a subscription of another customer.
    /// </summary>
    [HttpGet("subscriptions/{id:guid}/prices")]
    [ProducesResponseType<DataOutput<IReadOnlyList<CustomerPriceOption>>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<IReadOnlyList<CustomerPriceOption>>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<IReadOnlyList<CustomerPriceOption>>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<IReadOnlyList<CustomerPriceOption>?>>> Prices(Guid id) =>
        (await queryMediator.ExecuteQueryAsync<ListCustomerChangePricesQuery, CustomerChangePricesQueryOutput>(
            new ListCustomerChangePricesQuery { SubscriptionId = id, CustomerId = Caller.CustomerId!.Value },
            HttpContext.RequestAborted))
        .Select(output => output.Prices)
        .ToActionResult(statusMap: SubscriptionChangeMessages.StatusCodes);

    /// <summary>
    ///     Moves one of the customer's subscriptions to another price or number of seats (UC-28): an increase is charged
    ///     on its default card and applies at once (200, with the bill), or once a pending charge is confirmed (202); a
    ///     decrease is scheduled for the renewal (200). 400 for a quantity the price does not allow or nothing asked; 402
    ///     when the card is declined or there is none, and nothing changed; 404 for a subscription or price unknown to the
    ///     customer; 409 for a suspended or canceled subscription, or a change still awaiting its payment; 422 for a price
    ///     archived, not a plan's, or without an amount in the subscription's currency.
    /// </summary>
    [HttpPost("subscriptions/{id:guid}/change")]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<DataOutput<SubscriptionChangeCommandOutput?>>> Change(Guid id,
        [FromBody] ChangeCustomerSubscriptionCommand command)
    {
        command.SubscriptionId = id;
        command.CustomerId = Caller.CustomerId!.Value;

        return (await commandMediator.ExecuteCommandAsync<ChangeCustomerSubscriptionCommand,
                SubscriptionChangeCommandOutput>(command))
            .ToActionResult(statusMap: SubscriptionChangeMessages.StatusCodes);
    }

    /// <summary>
    ///     Cancels a subscription at the end of its period, the default (<c>timing</c> <c>AtPeriodEnd</c>, or no body),
    ///     or at once (<c>Immediately</c>); a suspended one is canceled at once. 404 for another customer's
    ///     subscription; 409 for one already canceled, or one whose payment is being confirmed (UC-29).
    /// </summary>
    [HttpPost("subscriptions/{id:guid}/cancel")]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<SubscriptionChangeCommandOutput?>>> Cancel(Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] CancelCustomerSubscriptionCommand? command)
    {
        command ??= new CancelCustomerSubscriptionCommand();
        command.SubscriptionId = id;
        command.CustomerId = Caller.CustomerId!.Value;

        return (await commandMediator.ExecuteCommandAsync<CancelCustomerSubscriptionCommand,
                SubscriptionChangeCommandOutput>(command))
            .ToActionResult(statusMap: SubscriptionChangeMessages.StatusCodes);
    }

    /// <summary>
    ///     Undoes a cancellation at the end of the period, until the period ends. 404 for another customer's
    ///     subscription; 409 when there is none to undo, or the subscription is canceled (UC-29 step 5).
    /// </summary>
    [HttpPost("subscriptions/{id:guid}/uncancel")]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<SubscriptionChangeCommandOutput?>>> Uncancel(Guid id) =>
        (await commandMediator.ExecuteCommandAsync<UncancelCustomerSubscriptionCommand,
            SubscriptionChangeCommandOutput>(new UncancelCustomerSubscriptionCommand
            {
                SubscriptionId = id,
                CustomerId = Caller.CustomerId!.Value
            })).ToActionResult(statusMap: SubscriptionChangeMessages.StatusCodes);

    /// <summary>
    ///     Pays an overdue bill with one of the customer's saved cards (UC-30); a new card is paid on the bill's page.
    ///     200 when paid, the subscription Active again; 202 while the company settles it; 402 when the card was
    ///     declined, or its bank asks for a step only typing the card can take; 404 for another customer's bill or card;
    ///     409 for a bill paid, void or not overdue, or one whose payment is being confirmed.
    /// </summary>
    [HttpPost("bills/{id:guid}/payments")]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<BillPageCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<BillPageCommandOutput?>>> PayBill(Guid id,
        [FromBody] PayCustomerBillCommand command)
    {
        command.BillId = id;
        command.CustomerId = Caller.CustomerId!.Value;

        return (await commandMediator.ExecuteCommandAsync<PayCustomerBillCommand, BillPageCommandOutput>(command))
            .ToActionResult(statusMap: BillPaymentMessages.StatusCodes);
    }

    /// <summary>The customer's name, email, billing country and CPF or CNPJ.</summary>
    [HttpGet("details")]
    [ProducesResponseType<DataOutput<CustomerDetailsView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CustomerDetailsView>>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<DataOutput<CustomerDetailsView?>>> Details() =>
        (await queryMediator.ExecuteQueryAsync<GetCustomerDetailsQuery, CustomerDetailsQueryOutput>(
            new GetCustomerDetailsQuery { CustomerId = Caller.CustomerId!.Value }, HttpContext.RequestAborted))
        .Select(output => output.Details)
        .ToActionResult(statusMap: CustomerAreaMessageMap.StatusCodes);

    /// <summary>
    ///     Saves the customer's name, billing country and CPF or CNPJ (FR-CA-06); their subscriptions keep their
    ///     currency (AF-04). 400 naming an invalid field (AF-02).
    /// </summary>
    [HttpPut("details")]
    [ProducesResponseType<DataOutput<CustomerDetailsView>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CustomerDetailsView>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<CustomerDetailsView>>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<DataOutput<CustomerDetailsView?>>> SaveDetails(
        [FromBody] UpdateCustomerDetailsCommand command)
    {
        command.CustomerId = Caller.CustomerId!.Value;

        return (await commandMediator.ExecuteCommandAsync<UpdateCustomerDetailsCommand, CustomerDetailsCommandOutput>(
                command))
            .Select(output => output.Details)
            .ToActionResult(statusMap: CustomerAreaMessageMap.StatusCodes);
    }

    /// <summary>Signs out: the session ends, and its token is refused from then on (FR-CA-08, FR-AU-11).</summary>
    [HttpDelete("session")]
    [ProducesResponseType<DataOutput<object>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<object>>(StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<DataOutput<object?>>> EndSession() =>
        (await commandMediator.ExecuteCommandAsync<EndCustomerSessionCommand, EndCustomerSessionCommandOutput>(
            new EndCustomerSessionCommand { SessionId = Caller.Id }))
        .Select(_ => (object?)null)
        .ToActionResult(statusMap: CustomerAreaMessageMap.StatusCodes);
}
