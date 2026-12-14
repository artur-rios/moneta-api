using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Shared.Scheduling;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Command.Jobs;

/// <summary>
///     UC-20 AF-16 (FR-GW-16): settles the card payments whose outcome the company left unknown, by the payment it holds
///     under each attempt's reference, once the company can find it; and UC-26 AF-03: the renewals' payments still
///     pending, by their id at the company or their reference.
/// </summary>
/// <remarks>
///     Two instances settling the same checkout are kept apart by its concurrency stamp: the second's save no longer
///     matches, and it changes nothing.
/// </remarks>
public sealed class SettlePaymentsJob(
    CheckoutPayments payments,
    Renewals renewals,
    TimeProvider clock,
    ILogger<SettlePaymentsJob> logger)
    : IScheduledJob
{
    public const int BatchSize = 50;

    /// <summary>
    ///     How long after an attempt starts it is searched for: Stripe makes a payment searchable in under a minute, and
    ///     its calls give up after 15 seconds, so the attempt's own call has ended by then.
    /// </summary>
    public static readonly TimeSpan SearchDelay = TimeSpan.FromMinutes(2);

    public string Name => "settle-payments";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var unsettled = await payments.UnsettledAsync(clock.GetUtcNow() - SearchDelay, BatchSize, cancellationToken);
        var settled = 0;

        foreach (var checkout in unsettled)
        {
            if (await payments.SettleUnknownAsync(checkout, cancellationToken))
            {
                settled++;
            }
        }

        if (unsettled.Count > 0)
        {
            logger.LogInformation("Settled {Settled} of {Count} card payments whose outcome was unknown", settled,
                unsettled.Count);
        }

        var pending = await renewals.PendingAsync(clock.GetUtcNow() - SearchDelay, BatchSize, cancellationToken);
        var resolved = 0;

        foreach (var payment in pending)
        {
            if (await renewals.SettleAsync(payment, cancellationToken))
            {
                resolved++;
            }
        }

        if (pending.Count > 0)
        {
            logger.LogInformation("Settled {Settled} of {Count} pending renewal payments", resolved, pending.Count);
        }
    }
}
