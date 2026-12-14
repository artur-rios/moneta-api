using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Checkouts;

namespace ArturRios.Moneta.Command.Output;

/// <summary>The checkout page after a command, with what the page needs next.</summary>
public class CheckoutPageCommandOutput : CommandOutput
{
    public CheckoutPageView Checkout { get; init; } = null!;

    /// <summary>The card fields to show (step 5).</summary>
    public CardEntryView? CardEntry { get; init; }

    /// <summary>What the company's widget needs to take the customer through their bank's step (step 8).</summary>
    public string? CustomerAction { get; init; }
}
