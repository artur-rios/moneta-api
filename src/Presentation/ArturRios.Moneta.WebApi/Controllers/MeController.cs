using ArturRios.Mediator.Query;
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

/// <summary>The signed-in person (FR-AU-04).</summary>
[Route("api/me")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class MeController(QueryMediator queryMediator) : Controller
{
    /// <summary>The sellers the person is a member of, by name, with their role in each.</summary>
    [HttpGet("sellers")]
    [ProducesResponseType<DataOutput<SellerMembershipsQueryOutput>>(StatusCodes.Status200OK)]
    public async Task<ActionResult<DataOutput<SellerMembershipsQueryOutput?>>> Sellers() =>
        (await queryMediator.ExecuteQueryAsync<ListMySellersQuery, SellerMembershipsQueryOutput>(
            new ListMySellersQuery { IdentityId = HttpContext.GetUser<MonetaCaller>()!.Id },
            HttpContext.RequestAborted)).ToActionResult(statusMap: SellerMessageMap.StatusCodes);
}
