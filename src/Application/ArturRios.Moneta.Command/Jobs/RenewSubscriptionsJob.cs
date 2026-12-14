using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Scheduling;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Command.Jobs;

/// <summary>
///     UC-26: each pass announces the trials ending in three days (FR-SB-09), reminds the yearly renewals seven days
///     ahead (FR-SB-08), ends the subscriptions set to cancel at their period's end (AF-04) and renews the ones whose
///     period or trial has ended (FR-SB-03), a batch of each at a time. A suspended seller's subscriptions wait until
///     the seller is reactivated, and are then renewed for what came due meanwhile (AF-02, FR-PL-13).
///     UC-27: a failed renewal is retried 1, 3 and 7 days after its due date, the subscription suspended 14 days after
///     it, and canceled at the end of the seller's suspension period; none of it runs for a suspended seller (AF-05).
/// </summary>
/// <remarks>
///     Two instances reaching the same subscription are kept apart by the bill of its next period, unique for its
///     subscription and start: the second's bill is refused, and it charges nothing (AF-09).
/// </remarks>
public sealed class RenewSubscriptionsJob(Renewals renewals, TimeProvider clock, ILogger<RenewSubscriptionsJob> logger)
    : IScheduledJob
{
    public const int BatchSize = 100;

    public string Name => "renew-subscriptions";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var trialsEndingBy = now.AddDays(3);
        var remindFrom = now.AddDays(7);

        foreach (var subscription in await renewals.ListAsync(x => x.State == SubscriptionState.Trialing &&
                                                                    x.TrialEnd <= trialsEndingBy &&
                                                                    x.TrialEndingAnnouncedAt == null,
                     BatchSize, cancellationToken))
        {
            await renewals.AnnounceTrialEndingAsync(subscription, cancellationToken);
        }

        foreach (var subscription in await renewals.ListAsync(x => x.State == SubscriptionState.Active &&
                                                                    !x.CancelAtPeriodEnd &&
                                                                    x.Price.Interval == PriceInterval.Yearly &&
                                                                    x.CurrentPeriodEnd <= remindFrom &&
                                                                    x.CurrentPeriodEnd > now &&
                                                                    (x.RenewalRemindedFor == null ||
                                                                     x.RenewalRemindedFor != x.CurrentPeriodEnd),
                     BatchSize, cancellationToken))
        {
            await renewals.RemindAsync(subscription, cancellationToken);
        }

        foreach (var subscription in await renewals.ListAsync(x => x.CancelAtPeriodEnd &&
                                                                    (x.State == SubscriptionState.Trialing ||
                                                                     x.State == SubscriptionState.Active ||
                                                                     x.State == SubscriptionState.PastDue) &&
                                                                    x.CurrentPeriodEnd <= now,
                     BatchSize, cancellationToken))
        {
            await renewals.EndAsync(subscription, cancellationToken);
        }

        // UC-27: retries, then suspensions, then the end of the suspension period.
        foreach (var bill in await renewals.RetriesDueAsync(now, BatchSize, cancellationToken))
        {
            await renewals.RetryAsync(bill, cancellationToken);
        }

        foreach (var bill in await renewals.SuspensionsDueAsync(now, BatchSize, cancellationToken))
        {
            await renewals.SuspendAsync(bill, cancellationToken);
        }

        foreach (var subscription in await renewals.ListAsync(x => x.State == SubscriptionState.Suspended &&
                                                                    x.SuspensionEndsAt <= now,
                     BatchSize, cancellationToken))
        {
            await renewals.EndSuspendedAsync(subscription, cancellationToken);
        }

        var due = await renewals.DueAsync(now, BatchSize, cancellationToken);
        var renewed = 0;

        foreach (var subscription in due)
        {
            if (await renewals.RenewAsync(subscription, cancellationToken))
            {
                renewed++;
            }
        }

        if (due.Count > 0)
        {
            logger.LogInformation("Billed {Renewed} of {Count} subscriptions due for renewal", renewed, due.Count);
        }
    }
}
