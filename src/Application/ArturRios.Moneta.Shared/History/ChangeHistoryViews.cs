using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.History;

/// <summary>
///     One change in the seller's history (FR-RP-04): who made it (their Heimdall identity, and their name and email
///     while they are a member; neither for the platform admin or a former member), which record, and its values before
///     and after as JSON, without secrets.
/// </summary>
public sealed record ChangeHistoryEntry(
    DateTimeOffset At,
    Guid Actor,
    string? ActorName,
    string? ActorEmail,
    ChangeRecordKind RecordKind,
    Guid RecordId,
    string? Before,
    string? After);

/// <summary>UC-44 step 4: the matching entries, newest first; <see cref="More" /> when older ones were left out.</summary>
public sealed record ChangeHistory(IReadOnlyList<ChangeHistoryEntry> Entries, bool More);
