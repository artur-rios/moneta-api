using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Apps;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Apps;

/// <summary><see cref="IEventRecorder" /> over the request's <see cref="AppDbContext" />, saved with its change.</summary>
public sealed class EventRecorder(AppDbContext db, TimeProvider clock) : IEventRecorder
{
    public async Task<Event> RecordAsync(Seller seller, string type, object data, CancellationToken cancellationToken)
    {
        if (!EventTypes.All.Contains(type))
        {
            throw new ArgumentException($"{type} is not an event type.", nameof(type));
        }

        var now = clock.GetUtcNow();
        var recorded = Event.Record(seller, type, data, now);
        var integrations = await db.Integrations.Include(x => x.Endpoint)
            .Where(x => x.Seller == seller && x.DeletedAt == null && x.Endpoint != null)
            .ToListAsync(cancellationToken);

        db.Events.Add(recorded);
        db.WebhookDeliveries.AddRange(integrations.Select(integration =>
            WebhookDelivery.Queue(recorded, integration, now)));

        return recorded;
    }
}
