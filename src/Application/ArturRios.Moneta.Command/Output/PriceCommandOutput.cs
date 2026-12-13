using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Catalogue;

namespace ArturRios.Moneta.Command.Output;

/// <summary>A price as created, changed or archived.</summary>
public class PriceCommandOutput : CommandOutput
{
    public Guid Id { get; init; }
    public Guid ProductId { get; init; }
    public long? AmountBrl { get; init; }
    public long? AmountUsd { get; init; }
    public PriceInterval? Interval { get; init; }
    public int? TrialDays { get; init; }
    public bool PerSeat { get; init; }
    public DateTimeOffset? UsedAt { get; init; }
    public DateTimeOffset? ArchivedAt { get; init; }

    public static PriceCommandOutput From(PriceView view) => new()
    {
        Id = view.Id,
        ProductId = view.ProductId,
        AmountBrl = view.AmountBrl,
        AmountUsd = view.AmountUsd,
        Interval = view.Interval,
        TrialDays = view.TrialDays,
        PerSeat = view.PerSeat,
        UsedAt = view.UsedAt,
        ArchivedAt = view.ArchivedAt
    };
}
