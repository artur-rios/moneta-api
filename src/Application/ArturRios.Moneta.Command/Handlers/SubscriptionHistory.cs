using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Output;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-44 step 1 (FR-RP-04): a member's change to a subscription in the seller's change history. A change that
///     succeeded and moved its terms, or charged a bill, is recorded after it is saved; one refused records nothing.
/// </summary>
public sealed class SubscriptionHistory(IAsyncRepository<Subscription, long> subscriptions, TimeProvider clock)
{
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> RecordAsync(Subscription subscription,
        Guid actor, Func<Task<DataOutput<SubscriptionChangeCommandOutput?>>> change)
    {
        var before = subscription.HistoryJson();
        var output = await change();
        var bill = output.Data?.Bill?.Id;

        if (output.Success && (bill is not null || subscription.HistoryJson() != before))
        {
            subscription.Record(actor, before, bill, clock.GetUtcNow());
            await subscriptions.UpdateAsync(subscription, CancellationToken.None);
        }

        return output;
    }
}
