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

/// <summary>A seller's settings (UC-07): read by any member, changed by its Owners and Admins.</summary>
[Route("api/sellers/{sellerId:guid}/settings")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class SellerSettingsController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    private Guid Caller => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>The seller's name, country, tax number, suspension and retention periods, and coupon-code choice.</summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<SellerSettingsQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SellerSettingsQueryOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<SellerSettingsQueryOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<SellerSettingsQueryOutput?>>> Get(Guid sellerId) =>
        (await queryMediator.ExecuteQueryAsync<GetSellerSettingsQuery, SellerSettingsQueryOutput>(
            new GetSellerSettingsQuery { SellerId = sellerId, IdentityId = Caller }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: SellerSettingsMessageMap.StatusCodes);

    /// <summary>
    ///     Saves every setting. Owners and Admins of an active seller. 400 naming each invalid field (a Brazilian seller's
    ///     tax number must be a valid CNPJ or CPF); 409 when the tax number is cleared while invoices are on.
    /// </summary>
    [HttpPut]
    [ProducesResponseType<DataOutput<SellerSettingsCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SellerSettingsCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<SellerSettingsCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<SellerSettingsCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<SellerSettingsCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<SellerSettingsCommandOutput?>>> Update(Guid sellerId,
        [FromBody] UpdateSellerSettingsCommand command)
    {
        command.SellerId = sellerId;
        command.ActingIdentityId = Caller;

        return (await commandMediator.ExecuteCommandAsync<UpdateSellerSettingsCommand, SellerSettingsCommandOutput>(
            command)).ToActionResult(statusMap: SellerSettingsMessageMap.StatusCodes);
    }
}
