using ArturRios.Mediator.Query;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.History;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.AppApi;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using ArturRios.Util.WebApi.Security.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>UC-44: every member reviews who changed what in the seller, and when.</summary>
[Route("api/sellers/{sellerId:guid}/history")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class SellerHistoryController(QueryMediator queryMediator) : Controller
{
    /// <summary>
    ///     The change history, newest first and at most 200 entries (<c>more</c> when older ones match too), filtered by
    ///     <c>kind</c> of record (<c>PaymentAccount</c>, <c>Member</c>, <c>Product</c>, <c>Price</c>, <c>Coupon</c>,
    ///     <c>Subscription</c>, <c>Refund</c>, <c>ManualPixPayment</c>, <c>Integration</c>, <c>Settings</c> or
    ///     <c>SellerState</c>), by <c>member</c> (a Heimdall identity) and by days <c>from</c> and <c>to</c> (UTC, both
    ///     included). 400 for an unknown kind or a period ending before it starts; 404 for a seller the person is not a
    ///     member of.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<ChangeHistory>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ChangeHistory>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<ChangeHistory>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<ChangeHistory>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<ChangeHistory?>>> List(Guid sellerId, [FromQuery] string? kind,
        [FromQuery] Guid? member, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to) =>
        (await queryMediator.ExecuteQueryAsync<ChangeHistoryQuery, ChangeHistoryQueryOutput>(new ChangeHistoryQuery
        {
            SellerId = sellerId,
            IdentityId = HttpContext.GetUser<MonetaCaller>()!.Id,
            Kind = kind,
            Member = member,
            From = from,
            To = to
        }, HttpContext.RequestAborted))
        .Select(output => new ChangeHistory(output.Entries, output.More))
        .ToActionResult(statusMap: ChangeHistoryMessages.StatusCodes);
}
