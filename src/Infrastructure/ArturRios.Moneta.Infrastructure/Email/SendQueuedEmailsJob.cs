using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Scheduling;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Email;

/// <summary>
///     Sends the queued emails whose next attempt is due (FR-EM-01, NFR-16): those Hermes could not take when they were
///     queued, and those whose sender stopped half-way.
/// </summary>
/// <remarks>
///     Each batch is claimed in one statement: the due rows are locked with <c>FOR UPDATE SKIP LOCKED</c> and leased for
///     <see cref="IEmailOutbox.LeaseLength" />, so another instance passes over them and nothing is held open while
///     Hermes is called. An attempt's outcome then sets the next attempt in place of the lease.
/// </remarks>
public sealed class SendQueuedEmailsJob(AppDbContext db, IEmailOutbox outbox, TimeProvider clock) : IScheduledJob
{
    public const int BatchSize = 50;

    /// <summary>The most batches one pass sends, so a backlog never holds the scheduler for long.</summary>
    public const int MaxBatches = 10;

    public string Name => "send-queued-emails";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        for (var batch = 0; batch < MaxBatches; batch++)
        {
            var ids = await ClaimAsync(cancellationToken);

            if (ids.Count == 0)
            {
                return;
            }

            var emails = await db.OutgoingEmails.Where(email => ids.Contains(email.Id))
                .OrderBy(email => email.Id).ToListAsync(cancellationToken);

            foreach (var email in emails)
            {
                await outbox.TrySendAsync(email, cancellationToken);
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
        var leasedUntil = now + IEmailOutbox.LeaseLength;
        const string pending = nameof(Domain.Enums.OutgoingEmailState.Pending);

        return await db.Database.SqlQuery<long>($"""
            UPDATE outgoing_email SET next_attempt_at = {leasedUntil}
            WHERE id IN (
                SELECT id FROM outgoing_email
                WHERE state = {pending} AND next_attempt_at <= {now}
                ORDER BY next_attempt_at
                LIMIT {BatchSize}
                FOR UPDATE SKIP LOCKED)
            RETURNING id AS "Value"
            """).ToListAsync(cancellationToken);
    }
}
