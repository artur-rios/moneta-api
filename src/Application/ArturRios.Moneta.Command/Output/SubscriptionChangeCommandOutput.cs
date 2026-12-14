using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Apps;

namespace ArturRios.Moneta.Command.Output;

/// <summary>
///     UC-28 step 6: the subscription with its new or scheduled terms, and the bill of the change when one was made.
/// </summary>
public class SubscriptionChangeCommandOutput : CommandOutput
{
    public AppSubscriptionView? Subscription { get; init; }

    public AppBillView? Bill { get; init; }
}
