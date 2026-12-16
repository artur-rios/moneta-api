using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Scheduling;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Command.Jobs;

/// <summary>
///     UC-34 step 3: asks the companies again, with the same key, for the refunds whose answer was lost, while the key
///     lasts (FR-GW-06); and refunds in full the payments confirmed after their checkout ended (FR-CK-30).
/// </summary>
public sealed class SettleRefundsJob(Refunds refunds, TimeProvider clock, ILogger<SettleRefundsJob> logger)
    : IScheduledJob
{
    public const int BatchSize = 50;

    /// <summary>How long a refund whose answer was lost is left before its company is asked again.</summary>
    public static readonly TimeSpan RetryDelay = TimeSpan.FromMinutes(5);

    /// <summary>
    ///     How long after it was made a refund is asked again: within Stripe's 24 hours of idempotency keys, past which a
    ///     repeat could refund twice. One still unanswered then is left Pending, for its company's events.
    /// </summary>
    public static readonly TimeSpan AskFor = TimeSpan.FromHours(23);

    public string Name => "settle-refunds";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var unanswered = await refunds.UnansweredAsync(now - RetryDelay, now - AskFor, BatchSize, cancellationToken);

        foreach (var refund in unanswered)
        {
            await refunds.AskAgainAsync(refund);
        }

        var owed = await refunds.OwedAsync(BatchSize, cancellationToken);

        foreach (var payment in owed)
        {
            await refunds.RefundAsync(payment, null, RefundKind.Automatic, Refund.ByApi, null, cancellationToken);
        }

        if (unanswered.Count + owed.Count > 0)
        {
            logger.LogInformation("Asked again for {Unanswered} refunds and refunded {Owed} late payments",
                unanswered.Count, owed.Count);
        }
    }
}
