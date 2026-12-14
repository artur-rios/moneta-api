using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>
///     UC-13 step 1: any member reads the seller's integrations not deleted, oldest first, with each active key's prefix,
///     creation and last use, never a key (FR-IN-06, FR-IN-07).
/// </summary>
public class ListIntegrationsQueryHandler(SellerAccess access, IAsyncReadOnlyRepository<Integration, long> integrations)
    : IQueryHandlerAsync<ListIntegrationsQuery, IntegrationsQueryOutput>
{
    public async Task<DataOutput<IntegrationsQueryOutput?>> HandleAsync(ListIntegrationsQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<IntegrationsQueryOutput?>.New;

        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var found = await integrations.Query().Include(x => x.ApiKeys).Include(x => x.Endpoint)
            .Where(x => x.Seller.PublicId == query.SellerId && x.DeletedAt == null)
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);

        return output.WithData(new IntegrationsQueryOutput { Integrations = [.. found.Select(IntegrationView.From)] })
            .WithMessage(IntegrationMessages.Retrieved);
    }
}

/// <summary>
///     UC-15 step 6: any member reads an integration's latest deliveries, newest first, with each one's attempts and
///     last outcome (FR-EV-10).
/// </summary>
public class ListDeliveriesQueryHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<Integration, long> integrations,
    IAsyncReadOnlyRepository<WebhookDelivery, long> deliveries)
    : IQueryHandlerAsync<ListDeliveriesQuery, DeliveriesQueryOutput>
{
    /// <summary>The most deliveries one answer lists.</summary>
    public const int Limit = 100;

    public async Task<DataOutput<DeliveriesQueryOutput?>> HandleAsync(ListDeliveriesQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<DeliveriesQueryOutput?>.New;

        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        // AF-06.
        if (!await integrations.Query().AnyAsync(x => x.PublicId == query.IntegrationId &&
                                                      x.Seller.PublicId == query.SellerId && x.DeletedAt == null,
                cancellationToken))
        {
            return output.WithError(IntegrationMessages.NotFound);
        }

        var found = await deliveries.Query().Include(x => x.Event)
            .Where(x => x.Integration.PublicId == query.IntegrationId)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .Take(Limit)
            .ToListAsync(cancellationToken);

        return output.WithData(new DeliveriesQueryOutput { Deliveries = [.. found.Select(WebhookDeliveryView.From)] })
            .WithMessage(DeliveryMessages.Retrieved);
    }
}
