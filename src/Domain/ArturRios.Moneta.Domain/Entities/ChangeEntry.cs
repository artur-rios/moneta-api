using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     One entry of a seller's change history (System Requirements Document §4.14): who changed which record, when, and
///     its values before and after, without secrets (FR-RP-04, FR-RP-06). Entries are only ever added.
/// </summary>
public class ChangeEntry : Entity<long>
{
    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    /// <summary>The member's or platform admin's Heimdall identity.</summary>
    public Guid Actor { get; init; }

    public ChangeRecordKind RecordKind { get; init; }

    /// <summary>The record's public identifier.</summary>
    public Guid RecordId { get; init; }

    /// <summary>The values before the change, as JSON; null when the record did not exist.</summary>
    public string? Before { get; init; }

    /// <summary>The values after the change, as JSON; null when the record was removed.</summary>
    public string? After { get; init; }

    public DateTimeOffset At { get; init; }
}
