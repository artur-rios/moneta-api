using ArturRios.Mediator.Command;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using ArturRios.Util.WebApi.Security.Extensions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>UC-34: an Owner or Admin refunds a payment of their seller in the seller area.</summary>
[Route("api/sellers/{sellerId:guid}/payments")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class SellerPaymentsController(CommandMediator commandMediator) : Controller
{
    /// <summary>
    ///     Refunds <c>amount</c>, in the payment's currency's minor units, or whatever remains when it is left out,
    ///     through the account that took the payment: 201 once the company returned the money, 202 while it confirms
    ///     it. 400 for an amount of zero or less or more than what remains, or nothing left to refund (AF-01); 403 for a
    ///     Viewer (AF-05) or a suspended seller; 404 for a payment of another seller (AF-06); 409 while another refund
    ///     of the payment is being confirmed; 422 past the company's time limit, 90 days for Pix (AF-02), or when the
    ///     company refuses or fails the refund (AF-04); 503 when the company could not be reached and nothing was
    ///     refunded (AF-03).
    /// </summary>
    [HttpPost("{id:guid}/refunds")]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status422UnprocessableEntity)]
    [ProducesResponseType<DataOutput<RefundCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<RefundCommandOutput?>>> Refund(Guid sellerId, Guid id,
        [FromBody(EmptyBodyBehavior = EmptyBodyBehavior.Allow)] RefundPaymentCommand? command)
    {
        command ??= new RefundPaymentCommand();
        command.SellerId = sellerId;
        command.PaymentId = id;
        command.ActingIdentityId = HttpContext.GetUser<MonetaCaller>()!.Id;

        return (await commandMediator.ExecuteCommandAsync<RefundPaymentCommand, RefundCommandOutput>(command))
            .ToActionResult(statusMap: RefundMessages.StatusCodes);
    }
}
