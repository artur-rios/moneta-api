using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Apps;

/// <summary>
///     Delivers the events whose next attempt is due (UC-15 steps 2 to 5, NFR-04), every pass of the scheduler.
/// </summary>
/// <remarks>
///     Each batch is claimed in one statement: the due rows are locked with <c>FOR UPDATE SKIP LOCKED</c> and leased for
///     <see cref="LeaseLength" />, so another instance passes over them (AF-07) and nothing is held open while the
///     endpoints are called. Each attempt's outcome then sets the next attempt in place of the lease.
/// </remarks>
public sealed class DeliverWebhooksJob(AppDbContext db, WebhookSender sender, TimeProvider clock) : IScheduledJob
{
    public const int BatchSize = 50;

    /// <summary>The most batches one pass sends, so a backlog never holds the scheduler for long.</summary>
    public const int MaxBatches = 10;

    /// <summary>Longer than one attempt can take, so a delivery is never sent by two instances at once.</summary>
    public static readonly TimeSpan LeaseLength = TimeSpan.FromMinutes(5);

    public string Name => "deliver-webhooks";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        for (var batch = 0; batch < MaxBatches; batch++)
        {
            var ids = await ClaimAsync(cancellationToken);

            if (ids.Count == 0)
            {
                return;
            }

            var deliveries = await db.WebhookDeliveries.Where(delivery => ids.Contains(delivery.Id))
                .Include(delivery => delivery.Event)
                .Include(delivery => delivery.Integration).ThenInclude(integration => integration.Endpoint)
                .OrderBy(delivery => delivery.Id).ToListAsync(cancellationToken);

            foreach (var delivery in deliveries)
            {
                await sender.SendAsync(delivery, cancellationToken);
                await db.SaveChangesAsync(cancellationToken);
            }

            if (ids.Count < BatchSize)
            {
                return;
            }
        }
    }

    private async Task<List<long>> ClaimAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var leasedUntil = now + LeaseLength;
        const string pending = nameof(WebhookDeliveryState.Pending);

        return await db.Database.SqlQuery<long>($"""
            UPDATE webhook_delivery SET next_attempt_at = {leasedUntil}
            WHERE id IN (
                SELECT id FROM webhook_delivery
                WHERE state = {pending} AND next_attempt_at <= {now}
                ORDER BY next_attempt_at
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED)
            RETURNING id AS "Value"
            """).ToListAsync(cancellationToken);
    }
}
