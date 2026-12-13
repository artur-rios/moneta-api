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

/// <summary>
///     A product's prices (UC-17), created, changed while unused and archived by the seller's Owners and Admins. Members
///     read them with the products.
/// </summary>
[Route("api/sellers/{sellerId:guid}")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class PricesController(CommandMediator commandMediator) : Controller
{
    private Guid Caller => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>
    ///     Prices a product that is not archived: <c>amountBrl</c> (centavos), <c>amountUsd</c> (cents) or both,
    ///     greater than zero; for a plan, <c>interval</c> (<c>Monthly</c> or <c>Yearly</c>), an optional
    ///     <c>trialDays</c> (1 to 365) and <c>perSeat</c>; for a one-off product, none of those. 400 naming each
    ///     problem; 409 when the product is archived.
    /// </summary>
    [HttpPost("products/{productId:guid}/prices")]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<PriceCommandOutput?>>> Create(Guid sellerId, Guid productId,
        [FromBody] CreatePriceCommand command)
    {
        command.SellerId = sellerId;
        command.ProductId = productId;
        command.ActingIdentityId = Caller;

        return (await commandMediator.ExecuteCommandAsync<CreatePriceCommand, PriceCommandOutput>(command))
            .ToActionResult(statusMap: PriceMessageMap.StatusCodes);
    }

    /// <summary>
    ///     Replaces every term of the price, under the same rules as creating it. Once a checkout has used the price,
    ///     any change is refused with 409: create a new price and archive this one.
    /// </summary>
    [HttpPut("prices/{priceId:guid}")]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<PriceCommandOutput?>>> Update(Guid sellerId, Guid priceId,
        [FromBody] UpdatePriceCommand command)
    {
        command.SellerId = sellerId;
        command.PriceId = priceId;
        command.ActingIdentityId = Caller;

        return (await commandMediator.ExecuteCommandAsync<UpdatePriceCommand, PriceCommandOutput>(command))
            .ToActionResult(statusMap: PriceMessageMap.StatusCodes);
    }

    /// <summary>
    ///     Archives the price: it is left out of new checkouts, and its subscriptions continue. Archiving it again
    ///     changes nothing.
    /// </summary>
    [HttpPost("prices/{priceId:guid}/archive")]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<PriceCommandOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<PriceCommandOutput?>>> Archive(Guid sellerId, Guid priceId) =>
        (await commandMediator.ExecuteCommandAsync<ArchivePriceCommand, PriceCommandOutput>(new ArchivePriceCommand
        {
            SellerId = sellerId,
            PriceId = priceId,
            ActingIdentityId = Caller
        })).ToActionResult(statusMap: PriceMessageMap.StatusCodes);
}
