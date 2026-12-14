using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Customers;

namespace ArturRios.Moneta.Command.Output;

/// <summary>UC-31: the card being added as it now stands, and what the page shows next.</summary>
public class MethodSetupCommandOutput : CommandOutput
{
    public MethodSetupView Setup { get; init; } = null!;

    /// <summary>The card fields to show (step 2).</summary>
    public CardEntryView? CardEntry { get; init; }

    /// <summary>What the company's widget needs to take the customer through their bank's step (AF-09).</summary>
    public string? CustomerAction { get; init; }
}

/// <summary>UC-31 step 6: the subscription's methods, as its customer now sees them.</summary>
public class SubscriptionMethodsCommandOutput : CommandOutput
{
    public CustomerMethodView DefaultMethod { get; init; } = null!;

    public CustomerMethodView? BackupMethod { get; init; }
}

/// <summary>UC-32: the method removed.</summary>
public class RemovedMethodCommandOutput : CommandOutput
{
    public CustomerMethodView Method { get; set; } = null!;
}
