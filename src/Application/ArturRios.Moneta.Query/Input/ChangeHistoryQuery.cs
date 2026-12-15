using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary>
///     <c>GET /api/sellers/{sellerId}/history</c> (UC-44): the entries of a <see cref="Kind" /> of record (a
///     <c>ChangeRecordKind</c> name, case ignored), made by a <see cref="Member" /> (a Heimdall identity), on the days
///     <see cref="From" /> to <see cref="To" /> (UTC, both included); each filter optional.
/// </summary>
public class ChangeHistoryQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    public Guid IdentityId { get; set; }

    public string? Kind { get; set; }

    public Guid? Member { get; set; }

    public DateOnly? From { get; set; }

    public DateOnly? To { get; set; }
}
