namespace ArturRios.Moneta.Domain.Entities;

/// <summary>When a change of price or seats takes effect (BR-37).</summary>
public enum PlanChangeTiming
{
    /// <summary>The terms asked for are the current ones: any scheduled change is dropped.</summary>
    Unchanged,

    /// <summary>An increase, or any change in a trial: it applies now, billed <see cref="PlanChange.Total" />.</summary>
    AtOnce,

    /// <summary>A decrease: it waits for the next renewal (FR-SB-23).</summary>
    AtRenewal
}

/// <summary>
///     UC-28: a change of a subscription's price or seats, as <see cref="Subscription.PlanChange" /> works it out: when
///     it applies, and for one that applies now, the bill's lines and total in whole minor units (FR-SB-31).
/// </summary>
/// <param name="StartsNewPeriod">
///     A move to a longer interval: the new period starts <paramref name="PeriodStart" />, billed in full less the
///     unused part of the current one.
/// </param>
public sealed record PlanChange(
    PlanChangeTiming Timing,
    Price Price,
    int Quantity,
    IReadOnlyList<BillLine> Lines,
    bool StartsNewPeriod,
    DateTimeOffset? PeriodStart,
    DateTimeOffset? PeriodEnd)
{
    public long Total => Lines.Sum(line => line.Amount);
}
