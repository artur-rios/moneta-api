using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Scheduling;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Command.Jobs;

/// <summary>
///     UC-25 expiry (FR-CK-28): every pass, the unpaid checkouts past their expiry are marked Expired and their apps are
///     told. A checkout waiting on the customer's bank step expires too; a payment its company confirms afterwards is
///     owed back (FR-CK-30).
/// </summary>
/// <remarks>
///     Two instances expiring the same checkout, or a payment saved while it expires, are kept apart by its concurrency
///     stamp: the second save no longer matches and changes nothing, and a checkout still due is expired next pass.
/// </remarks>
public sealed class ExpireCheckoutsJob(
    CheckoutPages pages,
    CheckoutEndings endings,
    TimeProvider clock,
    ILogger<ExpireCheckoutsJob> logger) : IScheduledJob
{
    public const int BatchSize = 100;

    public string Name => "expire-checkouts";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();

        // Checkout.DueToExpire, as a query.
        var due = await pages.ListAsync(x => x.ExpiresAt <= now &&
                                             (x.State == CheckoutState.Open || x.State == CheckoutState.Failed ||
                                              (x.State == CheckoutState.Processing && x.ConfirmationId != null)),
            BatchSize, cancellationToken);
        var expired = 0;

        foreach (var checkout in due)
        {
            if (await endings.EndAsync(checkout, CheckoutState.Expired))
            {
                expired++;
            }
        }

        if (due.Count > 0)
        {
            logger.LogInformation("Expired {Expired} of {Count} checkouts past their expiry", expired, due.Count);
        }
    }
}
