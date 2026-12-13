using ArturRios.Mediator.Command;
using ArturRios.Mediator.Query;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using ArturRios.Util.WebApi.Security.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     A seller's accounts at the payment companies (UC-08 to UC-10): read by any member, without secrets; connected,
///     ordered, replaced and removed by its Owners.
/// </summary>
[Route("api/sellers/{sellerId:guid}/payment-accounts")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class PaymentAccountsController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    private Guid Caller => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>
    ///     The seller's active payment accounts, oldest first: what each serves, its notification address, and at most the
    ///     last four characters of each secret (FR-PA-05).
    /// </summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<PaymentAccountsQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<PaymentAccountsQueryOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<PaymentAccountsQueryOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<PaymentAccountsQueryOutput?>>> List(Guid sellerId) =>
        (await queryMediator.ExecuteQueryAsync<ListPaymentAccountsQuery, PaymentAccountsQueryOutput>(
            new ListPaymentAccountsQuery { SellerId = sellerId, IdentityId = Caller }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: PaymentAccountMessageMap.StatusCodes);

    /// <summary>
    ///     Connects the seller's account at a company, after the company accepts its credentials. Owners of an active
    ///     seller. 400 naming each missing credential; 409 when the seller already has an account there; 422 when the
    ///     company rejects the credentials, or they are live outside production or a sandbox's in production; 503 when
    ///     the company cannot be reached. Nothing is saved unless it answers 201.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<DataOutput<PaymentAccountCommandOutput>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<PaymentAccountCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<PaymentAccountCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<PaymentAccountCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<PaymentAccountCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<PaymentAccountCommandOutput>>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<DataOutput<PaymentAccountCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<PaymentAccountCommandOutput?>>> Connect(Guid sellerId,
        [FromBody] ConnectPaymentAccountCommand command)
    {
        command.SellerId = sellerId;
        command.ActingIdentityId = Caller;

        return (await commandMediator.ExecuteCommandAsync<ConnectPaymentAccountCommand, PaymentAccountCommandOutput>(
            command)).ToActionResult(statusMap: PaymentAccountMessageMap.StatusCodes);
    }
}

/// <summary>The companies Moneta can connect accounts at, and the credentials each asks for (UC-08 step 2).</summary>
[Route("api/payment-companies")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class PaymentCompaniesController(QueryMediator queryMediator) : Controller
{
    /// <summary>Each company, and its credential fields in the order to ask for them; secret ones are never shown back.</summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<PaymentCompaniesQueryOutput>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<DataOutput<PaymentCompaniesQueryOutput?>>> List() =>
        (await queryMediator.ExecuteQueryAsync<ListPaymentCompaniesQuery, PaymentCompaniesQueryOutput>(
            new ListPaymentCompaniesQuery(), HttpContext.RequestAborted))
        .ToActionResult(statusMap: PaymentAccountMessageMap.StatusCodes);
}

/// <summary>
///     A seller's payment orders (UC-09): for each method and currency, the order in which checkouts use its payment
///     accounts and fall back along them. Read by any member; changed by its Owners.
/// </summary>
[Route("api/sellers/{sellerId:guid}/payment-orders")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class PaymentOrdersController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    private Guid Caller => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>Each order the release keeps (cards in BRL and in USD), its active accounts first to last.</summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<PaymentOrdersQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<PaymentOrdersQueryOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<PaymentOrdersQueryOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<PaymentOrdersQueryOutput?>>> List(Guid sellerId) =>
        (await queryMediator.ExecuteQueryAsync<ListPaymentOrdersQuery, PaymentOrdersQueryOutput>(
            new ListPaymentOrdersQuery { SellerId = sellerId, IdentityId = Caller }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: PaymentOrderMessageMap.StatusCodes);

    /// <summary>
    ///     Sets the orders given; those not given stay as they are. Owners of an active seller. Each order must list
    ///     every active account that serves its method and currency, once: 400 naming each account that is unknown,
    ///     removed, repeated, unable to serve it or left out, and when an account was connected or removed meanwhile.
    /// </summary>
    [HttpPut]
    [ProducesResponseType<DataOutput<PaymentOrdersCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<PaymentOrdersCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<PaymentOrdersCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<PaymentOrdersCommandOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<PaymentOrdersCommandOutput?>>> Change(Guid sellerId,
        [FromBody] ChangePaymentOrdersCommand command)
    {
        command.SellerId = sellerId;
        command.ActingIdentityId = Caller;

        return (await commandMediator.ExecuteCommandAsync<ChangePaymentOrdersCommand, PaymentOrdersCommandOutput>(
            command)).ToActionResult(statusMap: PaymentOrderMessageMap.StatusCodes);
    }
}
