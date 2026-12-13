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
///     A seller's coupons (UC-18): read by any member; created and archived by its Owners and Admins. A coupon never
///     changes.
/// </summary>
[Route("api/sellers/{sellerId:guid}/coupons")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class CouponsController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    private Guid Caller => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>Every coupon of the seller, archived ones included, oldest first.</summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<CouponsQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CouponsQueryOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<CouponsQueryOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<CouponsQueryOutput?>>> List(Guid sellerId) =>
        (await queryMediator.ExecuteQueryAsync<ListCouponsQuery, CouponsQueryOutput>(
            new ListCouponsQuery { SellerId = sellerId, IdentityId = Caller }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: CouponMessageMap.StatusCodes);

    /// <summary>
    ///     Creates a coupon: a <c>code</c> of at most 50 letters, digits, hyphens and underscores, unique in the seller
    ///     ignoring case (409 otherwise); <c>percentOff</c>, or <c>amountOff</c> in minor units with its
    ///     <c>currency</c> (BRL or USD); a <c>duration</c> of <c>Once</c>, <c>Repeating</c> with
    ///     <c>durationPeriods</c>, or <c>Forever</c>; and optionally <c>expiresAt</c>, <c>maxUses</c> and the
    ///     <c>products</c> it applies to, none meaning every product. 400 naming each problem.
    /// </summary>
    [HttpPost]
    [ProducesResponseType<DataOutput<CouponCommandOutput>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<CouponCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<CouponCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<CouponCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<CouponCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<CouponCommandOutput?>>> Create(Guid sellerId,
        [FromBody] CreateCouponCommand command)
    {
        command.SellerId = sellerId;
        command.ActingIdentityId = Caller;

        return (await commandMediator.ExecuteCommandAsync<CreateCouponCommand, CouponCommandOutput>(command))
            .ToActionResult(statusMap: CouponMessageMap.StatusCodes);
    }

    /// <summary>
    ///     Archives the coupon: it cannot be applied anew, and subscriptions using it keep it for its duration.
    ///     Archiving it again changes nothing.
    /// </summary>
    [HttpPost("{couponId:guid}/archive")]
    [ProducesResponseType<DataOutput<CouponCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<CouponCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<CouponCommandOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<CouponCommandOutput?>>> Archive(Guid sellerId, Guid couponId) =>
        (await commandMediator.ExecuteCommandAsync<ArchiveCouponCommand, CouponCommandOutput>(new ArchiveCouponCommand
        {
            SellerId = sellerId,
            CouponId = couponId,
            ActingIdentityId = Caller
        })).ToActionResult(statusMap: CouponMessageMap.StatusCodes);
}
