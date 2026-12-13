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
///     A seller's integrations, one per app, and their API keys (UC-13): read by any member; created, deleted and given
///     keys by its Owners and Admins. A key is shown in full only in the answer that creates it.
/// </summary>
[Route("api/sellers/{sellerId:guid}/integrations")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class IntegrationsController(CommandMediator commandMediator, QueryMediator queryMediator) : Controller
{
    private Guid Caller => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>
    ///     The seller's integrations, oldest first, each with its active keys: their prefix, creation and last use,
    ///     never the key. Deleted integrations and revoked keys are left out.
    /// </summary>
    [HttpGet]
    [ProducesResponseType<DataOutput<IntegrationsQueryOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<IntegrationsQueryOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<IntegrationsQueryOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<IntegrationsQueryOutput?>>> List(Guid sellerId) =>
        (await queryMediator.ExecuteQueryAsync<ListIntegrationsQuery, IntegrationsQueryOutput>(
            new ListIntegrationsQuery { SellerId = sellerId, IdentityId = Caller }, HttpContext.RequestAborted))
        .ToActionResult(statusMap: IntegrationMessageMap.StatusCodes);

    /// <summary>
    ///     Creates an integration with a <c>name</c> of at most 100 characters, unique among the seller's integrations
    ///     ignoring case (409 otherwise).
    /// </summary>
    [HttpPost]
    [ProducesResponseType<DataOutput<IntegrationCommandOutput>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<IntegrationCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<IntegrationCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<IntegrationCommandOutput>>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<DataOutput<IntegrationCommandOutput>>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<DataOutput<IntegrationCommandOutput?>>> Create(Guid sellerId,
        [FromBody] CreateIntegrationCommand command)
    {
        command.SellerId = sellerId;
        command.ActingIdentityId = Caller;

        return (await commandMediator.ExecuteCommandAsync<CreateIntegrationCommand, IntegrationCommandOutput>(command))
            .ToActionResult(statusMap: IntegrationMessageMap.StatusCodes);
    }

    /// <summary>Deletes the integration: its keys are refused from the next request on, and nothing is delivered to it.</summary>
    [HttpDelete("{integrationId:guid}")]
    [ProducesResponseType<DataOutput<IntegrationCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<IntegrationCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<IntegrationCommandOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<IntegrationCommandOutput?>>> Delete(Guid sellerId, Guid integrationId) =>
        (await commandMediator.ExecuteCommandAsync<DeleteIntegrationCommand, IntegrationCommandOutput>(
            new DeleteIntegrationCommand
            {
                SellerId = sellerId,
                IntegrationId = integrationId,
                ActingIdentityId = Caller
            })).ToActionResult(statusMap: IntegrationMessageMap.StatusCodes);

    /// <summary>
    ///     Creates an API key, which works beside the integration's others. <c>secret</c> holds the key: copy it into
    ///     the app now, since it is never shown again.
    /// </summary>
    [HttpPost("{integrationId:guid}/api-keys")]
    [ProducesResponseType<DataOutput<ApiKeyCommandOutput>>(StatusCodes.Status201Created)]
    [ProducesResponseType<DataOutput<ApiKeyCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<ApiKeyCommandOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<ApiKeyCommandOutput?>>> CreateKey(Guid sellerId, Guid integrationId) =>
        (await commandMediator.ExecuteCommandAsync<CreateApiKeyCommand, ApiKeyCommandOutput>(new CreateApiKeyCommand
        {
            SellerId = sellerId,
            IntegrationId = integrationId,
            ActingIdentityId = Caller
        })).ToActionResult(statusMap: IntegrationMessageMap.StatusCodes);

    /// <summary>Revokes the key: the App API refuses it from the next request on. Revoking it again changes nothing.</summary>
    [HttpDelete("{integrationId:guid}/api-keys/{keyId:guid}")]
    [ProducesResponseType<DataOutput<ApiKeyCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ApiKeyCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<ApiKeyCommandOutput>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<ApiKeyCommandOutput?>>> RevokeKey(Guid sellerId, Guid integrationId,
        Guid keyId) =>
        (await commandMediator.ExecuteCommandAsync<RevokeApiKeyCommand, ApiKeyCommandOutput>(new RevokeApiKeyCommand
        {
            SellerId = sellerId,
            IntegrationId = integrationId,
            KeyId = keyId,
            ActingIdentityId = Caller
        })).ToActionResult(statusMap: IntegrationMessageMap.StatusCodes);
}
