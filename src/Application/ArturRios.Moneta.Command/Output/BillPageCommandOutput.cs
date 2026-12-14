using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Customers;

namespace ArturRios.Moneta.Command.Output;

/// <summary>UC-30: the bill as it now stands, and what the page shows next.</summary>
public class BillPageCommandOutput : CommandOutput
{
    public BillPageView Bill { get; init; } = null!;

    /// <summary>The card fields to show (step 2).</summary>
    public CardEntryView? CardEntry { get; init; }

    /// <summary>What the company's widget needs to take the customer through their bank's step.</summary>
    public string? CustomerAction { get; init; }
}
