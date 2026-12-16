using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Scheduling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Infrastructure.Retention;

/// <summary>
///     UC-42 (FR-CU-09, FR-CU-10, BR-53): deletes, for each seller, the fiscal records and change history past its
///     retention period (<see cref="ArturRios.Moneta.Domain.Entities.Seller.RetentionCutoff" />), then the customers left with nothing.
///     <list type="bullet">
///         <item>
///             A bill goes with its lines, payments, refunds, disputes, receipt and the checkout that made it, once
///             every one of them is past the cutoff: each record is kept for at least its own period. A bill still open
///             is kept.
///         </item>
///         <item>
///             A customer goes once created before the cutoff with no bill, no subscription (AF-02) and no saved method
///             still held by a company, with their sessions, links, method setups, checkouts and removed methods.
///         </item>
///     </list>
///     Each seller is swept in one transaction under a transaction-scoped advisory lock, so two scheduler instances
///     never sweep the same seller at once and every record is deleted once (AF-03).
/// </summary>
public sealed class DeleteExpiredRecordsJob(
    AppDbContext context,
    RetentionSweeps sweeps,
    TimeProvider clock,
    ILogger<DeleteExpiredRecordsJob> logger) : IScheduledJob
{
    /// <summary>The bills or customers deleted per statement.</summary>
    public const int BatchSize = 500;

    public string Name => "delete-expired-records";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();

        if (!sweeps.Due(now))
        {
            return;
        }

        var sellers = await context.Sellers.AsNoTracking().OrderBy(x => x.Id).ToListAsync(cancellationToken);

        foreach (var seller in sellers)
        {
            var (bills, customers, entries) = await SweepAsync(seller.Id, seller.RetentionCutoff(now),
                cancellationToken);

            if (bills + customers + entries > 0)
            {
                logger.LogInformation(
                    "Deleted {Bills} bills, {Customers} customers and {Entries} change entries of seller {SellerId} past retention",
                    bills, customers, entries, seller.Id);
            }
        }

        sweeps.Swept(now);
    }

    private async Task<(int Bills, int Customers, int Entries)> SweepAsync(long sellerId, DateTimeOffset cutoff,
        CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
        var lockName = $"retention:{sellerId}";
        var locked = await context.Database
            .SqlQuery<bool>($"SELECT pg_try_advisory_xact_lock(hashtextextended({lockName}, 0)) AS \"Value\"")
            .SingleAsync(cancellationToken);

        if (!locked)
        {
            // AF-03: another instance is sweeping this seller.
            return (0, 0, 0);
        }

        var bills = 0;
        List<long> batch;

        do
        {
            batch = await context.Bills
                .Where(b => b.SellerId == sellerId && b.State != BillState.Open && b.DueAt < cutoff &&
                            !context.Payments.Any(p => p.BillId == b.Id &&
                                                       (p.CreatedAt >= cutoff ||
                                                        context.Refunds.Any(r =>
                                                            r.PaymentId == p.Id && r.CreatedAt >= cutoff) ||
                                                        context.Disputes.Any(d =>
                                                            d.PaymentId == p.Id && d.OpenedAt >= cutoff))) &&
                            !context.Receipts.Any(r => r.BillId == b.Id && r.IssuedAt >= cutoff))
                .OrderBy(b => b.Id).Select(b => b.Id).Take(BatchSize).ToListAsync(cancellationToken);

            await context.Checkouts.Where(x => x.BillId != null && batch.Contains(x.BillId.Value))
                .ExecuteDeleteAsync(cancellationToken);
            await context.Refunds.Where(x => batch.Contains(x.Payment.BillId)).ExecuteDeleteAsync(cancellationToken);
            await context.Disputes.Where(x => batch.Contains(x.Payment.BillId)).ExecuteDeleteAsync(cancellationToken);
            await context.Payments.Where(x => batch.Contains(x.BillId)).ExecuteDeleteAsync(cancellationToken);
            await context.Receipts.Where(x => batch.Contains(x.BillId)).ExecuteDeleteAsync(cancellationToken);
            // Their lines go by the foreign key's cascade.
            bills += await context.Bills.Where(x => batch.Contains(x.Id)).ExecuteDeleteAsync(cancellationToken);
        } while (batch.Count == BatchSize);

        var entries = await context.ChangeEntries.Where(x => x.SellerId == sellerId && x.At < cutoff)
            .ExecuteDeleteAsync(cancellationToken);

        var customers = 0;

        do
        {
            batch = await context.Customers
                .Where(c => c.SellerId == sellerId && c.CreatedAt < cutoff &&
                            !context.Bills.Any(b => b.CustomerId == c.Id) &&
                            !context.Subscriptions.Any(s => s.CustomerId == c.Id) &&
                            !context.PaymentMethods.Any(m => m.CustomerId == c.Id &&
                                                             (m.State != SavedMethodState.Removed || m.RemovalDue)))
                .OrderBy(c => c.Id).Select(c => c.Id).Take(BatchSize).ToListAsync(cancellationToken);

            await context.Checkouts.Where(x => x.CustomerId != null && batch.Contains(x.CustomerId.Value))
                .ExecuteDeleteAsync(cancellationToken);
            await context.MethodSetups.Where(x => batch.Contains(x.CustomerId)).ExecuteDeleteAsync(cancellationToken);
            await context.CustomerSessions.Where(x => batch.Contains(x.CustomerId))
                .ExecuteDeleteAsync(cancellationToken);
            await context.SessionLinks.Where(x => batch.Contains(x.CustomerId)).ExecuteDeleteAsync(cancellationToken);
            await context.PaymentMethods.Where(x => batch.Contains(x.CustomerId)).ExecuteDeleteAsync(cancellationToken);
            customers += await context.Customers.Where(x => batch.Contains(x.Id)).ExecuteDeleteAsync(cancellationToken);
        } while (batch.Count == BatchSize);

        await transaction.CommitAsync(cancellationToken);

        return (bills, customers, entries);
    }
}

/// <summary>
///     When this process last swept: once a UTC day is enough, since a cutoff moves only on 1 January or when a seller
///     changes its period, while the scheduler runs every job on every pass.
/// </summary>
public sealed class RetentionSweeps
{
    private DateOnly? _last;

    public bool Due(DateTimeOffset now)
    {
        lock (this)
        {
            return _last != DateOnly.FromDateTime(now.UtcDateTime);
        }
    }

    public void Swept(DateTimeOffset now)
    {
        lock (this)
        {
            _last = DateOnly.FromDateTime(now.UtcDateTime);
        }
    }
}
