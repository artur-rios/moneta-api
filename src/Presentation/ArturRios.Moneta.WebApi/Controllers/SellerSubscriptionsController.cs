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

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>UC-28: an Owner or Admin changes a subscription of their seller in the seller area.</summary>
[Route("api/sellers/{sellerId:guid}/subscriptions")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class SellerSubscriptionsController(CommandMediator commandMediator) : Controller
{
    /// <summary>
    ///     Changes the price, the seats, the coupon (<c>couponCode</c>, or <c>removeCoupon</c>) or several at once, each
    ///     checked before anything is charged: an increase is charged on the default card and applies at once (200), or
    ///     once a pending charge is confirmed (202); a decrease is scheduled for the renewal; a coupon applies from the
    ///     next bill. 400 for a quantity the price does not allow, a coupon that cannot apply, or nothing asked; 402 when
    ///     the card is declined or there is none, and nothing changed; 403 for a Viewer (AF-08) or a suspended seller; 404
    ///     for a subscription or price of another seller; 409 for a suspended or canceled subscription, or a change
    ///     awaiting its payment; 422 for a price that cannot be chosen.
    /// </summary>
    [HttpPost("{id:guid}/change")]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status402PaymentRequired)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<SubscriptionChangeCommandOutput>>(StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<DataOutput<SubscriptionChangeCommandOutput?>>> Change(Guid sellerId, Guid id,
        [FromBody] ChangeSellerSubscriptionCommand command)
    {
        command.SellerId = sellerId;
        command.SubscriptionId = id;
        command.ActingIdentityId = HttpContext.GetUser<MonetaCaller>()!.Id;

        return (await commandMediator.ExecuteCommandAsync<ChangeSellerSubscriptionCommand,
                SubscriptionChangeCommandOutput>(command))
            .ToActionResult(statusMap: SubscriptionChangeMessages.StatusCodes);
    }
}
