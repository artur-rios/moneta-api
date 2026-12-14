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
