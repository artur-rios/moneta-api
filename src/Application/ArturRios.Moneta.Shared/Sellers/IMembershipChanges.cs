using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Sellers;

/// <summary>How a change to a membership ended.</summary>
public enum MembershipChange
{
    Done,

    /// <summary>It would have left the seller without an Owner, so nothing was changed (FR-MB-09).</summary>
    LastOwner,

    /// <summary>Another request removed the member first.</summary>
    Gone
}

/// <summary>
///     Role changes and ends of membership as one write each, under a lock on the seller, so that two at once can never
///     leave it without an Owner (FR-MB-09, BR-06).
/// </summary>
public interface IMembershipChanges
{
    /// <summary>Gives <paramref name="member" /> <paramref name="role" />, recorded as <paramref name="actor" />'s.</summary>
    Task<MembershipChange> ChangeRoleAsync(Member member, MemberRole role, Guid actor, DateTimeOffset now,
        CancellationToken cancellationToken);

    /// <summary>Ends <paramref name="member" />'s membership, removed by, or left as, <paramref name="actor" />.</summary>
    Task<MembershipChange> EndAsync(Member member, Guid actor, DateTimeOffset now, CancellationToken cancellationToken);
}
