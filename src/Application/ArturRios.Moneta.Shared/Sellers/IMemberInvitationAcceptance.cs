using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Shared.Sellers;

/// <summary>
///     Accepting a member invitation as one write (FR-MB-05, UC-05 AF-05): the invitation is marked used only if it is
///     still open, and the membership is created only when it was.
/// </summary>
public interface IMemberInvitationAcceptance
{
    /// <summary>
    ///     Marks <paramref name="invitation" /> used and saves <paramref name="member" />, or does nothing and answers
    ///     false when another request used, revoked or outlived it first.
    /// </summary>
    Task<bool> TryAcceptAsync(MemberInvitation invitation, Member member, DateTimeOffset now,
        CancellationToken cancellationToken);
}
