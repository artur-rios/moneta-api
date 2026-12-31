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
///     The manual Pix payments of a seller that wait for a member's answer (UC-24): a customer chose Pix on a checkout
///     and was shown the seller's key, and the payment counts only once an Owner or Admin finds the money in the
///     seller's bank account and confirms it. Listed by any member; confirmed and rejected by the Owners and Admins of
///     an active seller.
/// </summary>
[Route("api/sellers/{sellerId:guid}/manual-pix-payments")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class ManualPixPaymentsController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    private Guid Caller => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>
    ///     The Pending manual Pix payments, the one waiting longest first, each with its amount, the reference its
    ///     Pix code carries, its customer and product, and where its checkout stands: confirming one whose checkout is
    ///     Expired or Canceled starts nothing, and the money must then be returned outside Moneta. At most 200 are
    ///     listed, and <c>more</c> says when others wait behind them. Any member, of a suspended seller too; payments
    ///     started before manual Pix was turned off are still listed.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<ManualPixPaymentsQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ManualPixPaymentsQueryOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<ManualPixPaymentsQueryOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<ManualPixPaymentsQueryOutput?>>> List(Guid sellerId) =>
        (await queryMediator.ExecuteQueryAsync<ManualPixPaymentsQuery, ManualPixPaymentsQueryOutput>(
            new ManualPixPaymentsQuery { SellerId = sellerId, IdentityId = Caller }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: ManualPixPaymentMessages.StatusCodes);

    /// <summary>
    ///     Confirms that the money arrived: the payment succeeds and its checkout is Paid, with the subscription or
    ///     the paid bill and the events of any paid checkout. When the checkout had already expired or been canceled,
    ///     the confirmation is recorded and nothing else happens: <c>payment.returnOutsideMoneta</c> is true and the
    ///     money must be returned to the customer outside Moneta, which never refunds a manual Pix payment itself.
    ///     Owners and Admins of an active seller: 403 for a Viewer or a suspended seller. 404 when the seller has no
    ///     manual Pix payment with that identifier; 409 when it was already confirmed or rejected, or changed while
    ///     this was answered. Nothing changes on a 403, 404 or 409.
    /// </summary>
    [HttpPost("{id:guid}/confirm")]
    [ProducesResponseType<DataOutput<ManualPixPaymentCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ManualPixPaymentCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<ManualPixPaymentCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<ManualPixPaymentCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<ManualPixPaymentCommandOutput?>>> Confirm(Guid sellerId, Guid id) =>
        (await commandMediator.ExecuteCommandAsync<ConfirmManualPixPaymentCommand, ManualPixPaymentCommandOutput>(
            new ConfirmManualPixPaymentCommand { SellerId = sellerId, PaymentId = id, ActingIdentityId = Caller }))
        .ToActionResult(statusMap: ManualPixPaymentMessages.StatusCodes);

    /// <summary>
    ///     Rejects a payment whose money did not arrive: the payment fails, and its checkout is Failed with the
    ///     failure code <c>manual_pix_rejected</c>, so the customer may pay again until it expires. A checkout that had
    ///     already expired or been canceled stays as it is. Same callers and refusals as the confirmation.
    /// </summary>
    [HttpPost("{id:guid}/reject")]
    [ProducesResponseType<DataOutput<ManualPixPaymentCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ManualPixPaymentCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<ManualPixPaymentCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<ManualPixPaymentCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<ManualPixPaymentCommandOutput?>>> Reject(Guid sellerId, Guid id) =>
        (await commandMediator.ExecuteCommandAsync<RejectManualPixPaymentCommand, ManualPixPaymentCommandOutput>(
            new RejectManualPixPaymentCommand { SellerId = sellerId, PaymentId = id, ActingIdentityId = Caller }))
        .ToActionResult(statusMap: ManualPixPaymentMessages.StatusCodes);
}
