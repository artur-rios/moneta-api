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
///     A seller's manual Pix (UC-11): the last resort a checkout in BRL offers when no Pix payment account is available,
///     paid to the seller's own Pix key and confirmed by hand. Read by any member; turned on and off by the seller's
///     Owners.
/// </summary>
[Route("api/sellers/{sellerId:guid}/manual-pix")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class ManualPixController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    private Guid Caller => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>
    ///     Whether manual Pix is on, and the key, name and city it has, which it keeps while off. A seller that never
    ///     turned it on is off, with none of the three. Any member, of a suspended seller too.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<ManualPixQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ManualPixQueryOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<ManualPixQueryOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<ManualPixQueryOutput?>>> Get(Guid sellerId) =>
        (await queryMediator.ExecuteQueryAsync<GetManualPixQuery, ManualPixQueryOutput>(
            new GetManualPixQuery { SellerId = sellerId, IdentityId = Caller }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: ManualPixMessageMap.StatusCodes);

    /// <summary>
    ///     Turns manual Pix on with the seller's Pix key and the receiver's name and city, or changes them while it is on.
    ///     Owners of an active seller. The key is a CPF or CNPJ with valid check digits, an email, a phone with its plus
    ///     sign and country (+5511987654321) or a random key (a UUID); it is taken with or without punctuation and
    ///     answered as kept, without it. 400 naming each field that is missing or invalid: the key, the name (at most 25
    ///     characters) and the city (at most 15).
    /// </summary>
    [HttpPut]
    [ProducesResponseType<DataOutput<ManualPixCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ManualPixCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<ManualPixCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<ManualPixCommandOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<ManualPixCommandOutput?>>> TurnOn(Guid sellerId,
        [FromBody] TurnManualPixOnCommand command)
    {
        command.SellerId = sellerId;
        command.ActingIdentityId = Caller;

        return (await commandMediator.ExecuteCommandAsync<TurnManualPixOnCommand, ManualPixCommandOutput>(command))
            .ToActionResult(statusMap: ManualPixMessageMap.StatusCodes);
    }

    /// <summary>
    ///     Turns manual Pix off, keeping its key, name and city. Owners of an active seller. Off already, or never
    ///     turned on, it is answered as it is and nothing changes.
    /// </summary>
    [HttpDelete]
    [ProducesResponseType<DataOutput<ManualPixCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ManualPixCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<ManualPixCommandOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<ManualPixCommandOutput?>>> TurnOff(Guid sellerId) =>
        (await commandMediator.ExecuteCommandAsync<TurnManualPixOffCommand, ManualPixCommandOutput>(
            new TurnManualPixOffCommand { SellerId = sellerId, ActingIdentityId = Caller }))
        .ToActionResult(statusMap: ManualPixMessageMap.StatusCodes);
}
