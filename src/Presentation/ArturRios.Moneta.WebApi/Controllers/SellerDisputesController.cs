using ArturRios.Mediator.Query;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Disputes;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.AppApi;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using ArturRios.Util.WebApi.Security.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>UC-35 step 5: every member sees the seller's disputes, and answers each at its company.</summary>
[Route("api/sellers/{sellerId:guid}/disputes")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class SellerDisputesController(QueryMediator queryMediator) : Controller
{
    /// <summary>
    ///     The seller's disputes, the open ones first, then the newest, at most 200 (<c>more</c> when there are others),
    ///     each with <c>companyUrl</c>, where it is answered at the company (FR-RF-13). 404 for a seller the person is
    ///     not a member of.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<SellerDisputes>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SellerDisputes>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<SellerDisputes>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<SellerDisputes?>>> List(Guid sellerId) =>
        (await queryMediator.ExecuteQueryAsync<DisputesQuery, DisputesQueryOutput>(new DisputesQuery
        {
            SellerId = sellerId,
            IdentityId = HttpContext.GetUser<MonetaCaller>()!.Id
        }, HttpContext.RequestAborted))
        .Select(output => new SellerDisputes(output.Disputes, output.More))
        .ToActionResult(statusMap: DisputeMessages.StatusCodes);
}
