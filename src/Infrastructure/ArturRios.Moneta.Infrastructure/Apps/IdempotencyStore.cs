using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Apps;

/// <summary>
///     <see cref="IIdempotencyStore" /> on PostgreSQL. A transaction-scoped advisory lock on the seller and key makes a
///     second request under the key wait until the first commits; the request's own changes are saved through the same
///     scoped context, inside the same transaction, as its answer.
/// </summary>
public sealed class IdempotencyStore(AppDbContext context, TimeProvider clock) : IIdempotencyStore
{
    public async Task<IdempotencyOutcome> RunOnceAsync(Guid sellerId, string key, byte[] requestHash,
        Func<Task<IdempotentAnswer?>> run, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var seller = await context.Sellers.Where(x => x.PublicId == sellerId).Select(x => x.Id)
            .SingleAsync(cancellationToken);
        var lockName = $"idempotency:{seller}:{key}";
        await context.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({lockName}, 0))", cancellationToken);

        var now = clock.GetUtcNow();
        var record = await context.IdempotencyRecords
            .FirstOrDefaultAsync(x => x.SellerId == seller && x.Key == key, cancellationToken);

        if (record is not null && record.ExpiresAt > now)
        {
            await transaction.CommitAsync(cancellationToken);

            return record.Matches(requestHash)
                ? new IdempotencyOutcome.Replayed(new IdempotentAnswer(record.StatusCode, record.Response))
                : new IdempotencyOutcome.Mismatched();
        }

        if (record is not null)
        {
            context.IdempotencyRecords.Remove(record);
        }

        var answer = await run();

        if (answer is not null)
        {
            context.IdempotencyRecords.Add(new IdempotencyRecord
            {
                SellerId = seller,
                Key = key,
                RequestHash = requestHash,
                StatusCode = answer.StatusCode,
                Response = answer.Body,
                CreatedAt = now,
                ExpiresAt = now + IdempotencyRecord.Lifetime
            });
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new IdempotencyOutcome.Ran();
    }
}

/// <summary>Removes the idempotency records past their 24 hours (FR-CK-02).</summary>
public sealed class PurgeIdempotencyRecordsJob(AppDbContext context, TimeProvider clock) : IScheduledJob
{
    public string Name => "purge-idempotency-records";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await context.IdempotencyRecords.Where(x => x.ExpiresAt <= now).ExecuteDeleteAsync(cancellationToken);
    }
}
