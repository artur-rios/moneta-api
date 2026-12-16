using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Data.Relational.Core.Repositories;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Secrets;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>The integrations UC-13 acts on: the seller's own, not deleted (AF-04).</summary>
internal static class LiveIntegrations
{
    public static Task<Integration?> FindAsync(this IAsyncRepository<Integration, long> integrations, Guid sellerId,
        Guid integrationId, CancellationToken cancellationToken) =>
        integrations.Query().Include(x => x.Seller).Include(x => x.ApiKeys).Include(x => x.Endpoint)
            .FirstOrDefaultAsync(x => x.PublicId == integrationId && x.Seller.PublicId == sellerId &&
                                      x.DeletedAt == null, cancellationToken);
}

/// <summary>
///     UC-13 step 2: an Owner or Admin of an active seller creates an integration under a name no other live integration
///     of the seller has, ignoring case (FR-IN-01).
/// </summary>
public class CreateIntegrationCommandHandler(
    SellerAccess access,
    IAsyncRepository<Integration, long> integrations,
    IValidator<CreateIntegrationCommand> validator,
    TimeProvider clock) : ICommandHandlerAsync<CreateIntegrationCommand, IntegrationCommandOutput>
{
    public async Task<DataOutput<IntegrationCommandOutput?>> HandleAsync(CreateIntegrationCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<IntegrationCommandOutput?>.New;

        // AF-01, AF-07.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageIntegrations, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        // AF-02.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var name = Integration.Normalize(command.Name!);

        if (await integrations.Query().AnyAsync(x => x.Seller.PublicId == command.SellerId &&
                                                     x.NormalizedName == name && x.DeletedAt == null,
                cancellationToken))
        {
            return output.WithError(IntegrationMessages.NameTaken);
        }

        var integration = Integration.Create(allowed.Member!.Seller, command.Name!, command.ActingIdentityId,
            clock.GetUtcNow());
        var created = await integrations.CreateAsync(integration, cancellationToken);

        if (!created.Success)
        {
            // Another request took the name between the check and here.
            return created.Errors.Contains(RelationalErrors.UniqueViolationMessage)
                ? output.WithError(IntegrationMessages.NameTaken)
                : output.WithErrors(created.Errors);
        }

        return output.WithData(new IntegrationCommandOutput { Integration = IntegrationView.From(integration) })
            .WithMessage(IntegrationMessages.Created);
    }
}

/// <summary>UC-13 step 6: the integration's keys are revoked with it, and it is gone from then on (FR-IN-08).</summary>
public class DeleteIntegrationCommandHandler(
    SellerAccess access,
    IAsyncRepository<Integration, long> integrations,
    TimeProvider clock) : ICommandHandlerAsync<DeleteIntegrationCommand, IntegrationCommandOutput>
{
    public async Task<DataOutput<IntegrationCommandOutput?>> HandleAsync(DeleteIntegrationCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<IntegrationCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageIntegrations, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var integration = await integrations.FindAsync(command.SellerId, command.IntegrationId, cancellationToken);

        if (integration is null)
        {
            return output.WithError(IntegrationMessages.NotFound);
        }

        integration.Delete(command.ActingIdentityId, clock.GetUtcNow());
        var saved = await integrations.UpdateAsync(integration, cancellationToken);

        return saved.Success
            ? output.WithData(new IntegrationCommandOutput { Integration = IntegrationView.From(integration) })
                .WithMessage(IntegrationMessages.Deleted)
            : output.WithErrors(saved.Errors);
    }
}

/// <summary>UC-13 step 3: a new key, shown in full in this answer only, beside the others (FR-IN-02 to FR-IN-04).</summary>
public class CreateApiKeyCommandHandler(
    SellerAccess access,
    IAsyncRepository<Integration, long> integrations,
    TimeProvider clock) : ICommandHandlerAsync<CreateApiKeyCommand, ApiKeyCommandOutput>
{
    public async Task<DataOutput<ApiKeyCommandOutput?>> HandleAsync(CreateApiKeyCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ApiKeyCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageIntegrations, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var integration = await integrations.FindAsync(command.SellerId, command.IntegrationId, cancellationToken);

        if (integration is null)
        {
            return output.WithError(IntegrationMessages.NotFound);
        }

        var (key, secret) = integration.IssueKey(command.ActingIdentityId, clock.GetUtcNow());
        var saved = await integrations.UpdateAsync(integration, cancellationToken);

        return saved.Success
            ? output.WithData(new ApiKeyCommandOutput { Key = ApiKeyView.From(key), Secret = secret })
                .WithMessage(IntegrationMessages.KeyCreated)
            : output.WithErrors(saved.Errors);
    }
}

/// <summary>UC-13 step 4: refused from the next request on (FR-IN-05); revoked again, nothing changes (AF-06).</summary>
public class RevokeApiKeyCommandHandler(
    SellerAccess access,
    IAsyncRepository<Integration, long> integrations,
    TimeProvider clock) : ICommandHandlerAsync<RevokeApiKeyCommand, ApiKeyCommandOutput>
{
    public async Task<DataOutput<ApiKeyCommandOutput?>> HandleAsync(RevokeApiKeyCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ApiKeyCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageIntegrations, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var integration = await integrations.FindAsync(command.SellerId, command.IntegrationId, cancellationToken);

        if (integration is null)
        {
            return output.WithError(IntegrationMessages.NotFound);
        }

        var key = integration.ApiKeys.FirstOrDefault(x => x.PublicId == command.KeyId);

        if (key is null)
        {
            return output.WithError(IntegrationMessages.KeyNotFound);
        }

        if (integration.RevokeKey(key, command.ActingIdentityId, clock.GetUtcNow()))
        {
            var saved = await integrations.UpdateAsync(integration, cancellationToken);

            if (!saved.Success)
            {
                return output.WithErrors(saved.Errors);
            }
        }

        return output.WithData(new ApiKeyCommandOutput { Key = ApiKeyView.From(key) })
            .WithMessage(IntegrationMessages.KeyRevoked);
    }
}

/// <summary>
///     UC-14 steps 1 to 3: the first endpoint gets a signing secret, shown in this answer only and stored encrypted
///     (FR-EV-01, FR-EV-02); an endpoint already set changes its address and keeps its secret (AF-03).
/// </summary>
public class SetWebhookEndpointCommandHandler(
    SellerAccess access,
    IAsyncRepository<Integration, long> integrations,
    IValidator<SetWebhookEndpointCommand> validator,
    ISecretProtector protector,
    TimeProvider clock) : ICommandHandlerAsync<SetWebhookEndpointCommand, WebhookEndpointCommandOutput>
{
    public async Task<DataOutput<WebhookEndpointCommandOutput?>> HandleAsync(SetWebhookEndpointCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<WebhookEndpointCommandOutput?>.New;

        // AF-01, AF-06.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageIntegrations, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        // AF-02.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        // AF-05.
        var integration = await integrations.FindAsync(command.SellerId, command.IntegrationId, cancellationToken);

        if (integration is null)
        {
            return output.WithError(IntegrationMessages.NotFound);
        }

        string? secret = null;
        var now = clock.GetUtcNow();

        if (integration.Endpoint is null)
        {
            secret = WebhookEndpoint.NewSecret();
            integration.SetEndpoint(command.Url!, protector.Protect(secret), protector.CurrentVersion,
                command.ActingIdentityId, now);
        }
        else
        {
            integration.ChangeEndpointUrl(command.Url!, command.ActingIdentityId, now);
        }

        var saved = await integrations.UpdateAsync(integration, cancellationToken);

        return saved.Success
            ? output.WithData(new WebhookEndpointCommandOutput
            {
                Endpoint = WebhookEndpointView.From(integration.Endpoint!),
                Secret = secret
            })
                .WithMessage(secret is null ? WebhookEndpointMessages.Changed : WebhookEndpointMessages.Set)
            : output.WithErrors(saved.Errors);
    }
}

/// <summary>UC-14 step 4: a new secret, shown in this answer only; the old one signs nothing more (FR-EV-03).</summary>
public class ReplaceWebhookSecretCommandHandler(
    SellerAccess access,
    IAsyncRepository<Integration, long> integrations,
    ISecretProtector protector,
    TimeProvider clock) : ICommandHandlerAsync<ReplaceWebhookSecretCommand, WebhookEndpointCommandOutput>
{
    public async Task<DataOutput<WebhookEndpointCommandOutput?>> HandleAsync(ReplaceWebhookSecretCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<WebhookEndpointCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageIntegrations, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var integration = await integrations.FindAsync(command.SellerId, command.IntegrationId, cancellationToken);

        if (integration is null)
        {
            return output.WithError(IntegrationMessages.NotFound);
        }

        if (integration.Endpoint is null)
        {
            return output.WithError(WebhookEndpointMessages.NotSet);
        }

        var secret = WebhookEndpoint.NewSecret();
        integration.ReplaceEndpointSecret(protector.Protect(secret), protector.CurrentVersion,
            command.ActingIdentityId, clock.GetUtcNow());
        var saved = await integrations.UpdateAsync(integration, cancellationToken);

        return saved.Success
            ? output.WithData(new WebhookEndpointCommandOutput
            {
                Endpoint = WebhookEndpointView.From(integration.Endpoint),
                Secret = secret
            })
                .WithMessage(WebhookEndpointMessages.SecretReplaced)
            : output.WithErrors(saved.Errors);
    }
}

/// <summary>UC-14 step 5: nothing more is delivered to the integration (FR-EV-04); removed again, nothing changes.</summary>
public class RemoveWebhookEndpointCommandHandler(
    SellerAccess access,
    IAsyncRepository<Integration, long> integrations,
    TimeProvider clock) : ICommandHandlerAsync<RemoveWebhookEndpointCommand, WebhookEndpointCommandOutput>
{
    public async Task<DataOutput<WebhookEndpointCommandOutput?>> HandleAsync(RemoveWebhookEndpointCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<WebhookEndpointCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageIntegrations, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var integration = await integrations.FindAsync(command.SellerId, command.IntegrationId, cancellationToken);

        if (integration is null)
        {
            return output.WithError(IntegrationMessages.NotFound);
        }

        if (integration.RemoveEndpoint(command.ActingIdentityId, clock.GetUtcNow()))
        {
            var saved = await integrations.UpdateAsync(integration, cancellationToken);

            if (!saved.Success)
            {
                return output.WithErrors(saved.Errors);
            }
        }

        return output.WithData(new WebhookEndpointCommandOutput()).WithMessage(WebhookEndpointMessages.Removed);
    }
}

/// <summary>
///     UC-15 step 6: an Owner or Admin sends an event to an integration again (FR-EV-11), which the scheduler delivers
///     with the event's identifier (FR-EV-08). One already waiting is not queued twice.
/// </summary>
public class ResendEventCommandHandler(
    SellerAccess access,
    IAsyncRepository<Integration, long> integrations,
    IAsyncReadOnlyRepository<Event, long> events,
    IAsyncRepository<WebhookDelivery, long> deliveries,
    TimeProvider clock) : ICommandHandlerAsync<ResendEventCommand, DeliveryCommandOutput>
{
    public async Task<DataOutput<DeliveryCommandOutput?>> HandleAsync(ResendEventCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<DeliveryCommandOutput?>.New;

        // AF-05.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageIntegrations, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        // AF-06.
        var integration = await integrations.FindAsync(command.SellerId, command.IntegrationId, cancellationToken);

        if (integration is null)
        {
            return output.WithError(IntegrationMessages.NotFound);
        }

        var recorded = await events.Query().FirstOrDefaultAsync(x => x.PublicId == command.EventId &&
                                                                     x.Seller.PublicId == command.SellerId,
            cancellationToken);

        if (recorded is null)
        {
            return output.WithError(DeliveryMessages.EventNotFound);
        }

        if (integration.Endpoint is null)
        {
            return output.WithError(WebhookEndpointMessages.NotSet);
        }

        var waiting = await deliveries.Query().Include(x => x.Event).FirstOrDefaultAsync(x =>
            x.Event.PublicId == recorded.PublicId && x.Integration.PublicId == integration.PublicId &&
            x.State == WebhookDeliveryState.Pending, cancellationToken);

        if (waiting is not null)
        {
            return output.WithData(new DeliveryCommandOutput { Delivery = WebhookDeliveryView.From(waiting) })
                .WithMessage(DeliveryMessages.Queued);
        }

        var delivery = WebhookDelivery.Queue(recorded, integration, clock.GetUtcNow());
        var created = await deliveries.CreateAsync(delivery, cancellationToken);

        return created.Success
            ? output.WithData(new DeliveryCommandOutput { Delivery = WebhookDeliveryView.From(delivery) })
                .WithMessage(DeliveryMessages.Queued)
            : output.WithErrors(created.Errors);
    }
}
