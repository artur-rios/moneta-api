using System.Text;
using ArturRios.Mediator.Command;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using Microsoft.AspNetCore.Mvc;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     The payment companies' notifications (FR-GW-07 – FR-GW-13), each at its account's own address. They carry no token:
///     each is verified by its company's signature before anything is read from it, and one that fails changes nothing.
///     200 once applied, or for a kind nothing here acts on; 400 when it fails verification; 404 for an address no account
///     has; 503 when it cannot be verified or applied now, so the company sends it again.
/// </summary>
[Route("webhooks/{company}/{accountId:guid}")]
[AllowAnonymous]
public class NotificationsController(CommandMediator commandMediator) : Controller
{
    /// <summary>The largest notification body read: a company's event is far smaller.</summary>
    public const long MaxBodyBytes = 1024 * 1024;

    /// <summary>A notification, its body read as sent, since its signature covers it byte for byte.</summary>
    [HttpPost]
    [RequestSizeLimit(MaxBodyBytes)]
    [ProducesResponseType<DataOutput<NotificationCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<NotificationCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<NotificationCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<NotificationCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<NotificationCommandOutput?>>> Receive(string company, Guid accountId)
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var body = await reader.ReadToEndAsync(HttpContext.RequestAborted);
        var headers = Request.Headers.ToDictionary(x => x.Key, x => x.Value.ToString(), StringComparer.OrdinalIgnoreCase);

        return (await commandMediator.ExecuteCommandAsync<ReceiveNotificationCommand, NotificationCommandOutput>(
                new ReceiveNotificationCommand
                {
                    Company = company,
                    AccountId = accountId,
                    Headers = headers,
                    Body = body
                }, HttpContext.RequestAborted))
            .ToActionResult(statusMap: NotificationMessageMap.StatusCodes);
    }
}
