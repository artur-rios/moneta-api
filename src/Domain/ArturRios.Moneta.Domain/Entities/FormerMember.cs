using ArturRios.Data.Relational.Core.Entities;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A person who was a member of a seller and was removed or left (UC-06), so that their requests on it are refused as
///     no longer theirs (FR-MB-10) rather than answered as if the seller did not exist. One per person and seller; joining
///     again makes them a member, which is checked first.
/// </summary>
public class FormerMember : Entity<long>
{
    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    /// <summary>Heimdall's public identity of the person.</summary>
    public Guid HeimdallIdentityId { get; init; }

    public DateTimeOffset EndedAt { get; set; }

    public static FormerMember Create(Seller seller, Guid heimdallIdentityId, DateTimeOffset endedAt) => new()
    {
        Seller = seller,
        HeimdallIdentityId = heimdallIdentityId,
        EndedAt = endedAt
    };
}
