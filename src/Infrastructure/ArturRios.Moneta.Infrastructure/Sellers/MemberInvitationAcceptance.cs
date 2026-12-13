using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Sellers;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Sellers;

/// <summary>
///     <see cref="IMemberInvitationAcceptance" /> on PostgreSQL, as <see cref="SellerInvitationAcceptance" />: an
///     <c>UPDATE</c> whose condition is "still open" first, and the membership's insert only when it took, so a second
///     request finds the invitation used and writes nothing (UC-05 AF-05).
/// </summary>
public sealed class MemberInvitationAcceptance(AppDbContext context) : IMemberInvitationAcceptance
{
    public async Task<bool> TryAcceptAsync(MemberInvitation invitation, Member member, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var strategy = context.Database.CreateExecutionStrategy();

        var accepted = await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            var used = await context.MemberInvitations
                .Where(x => x.Id == invitation.Id && x.State == InvitationState.Open && x.ExpiresAt > now)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(x => x.State, InvitationState.Accepted)
                    .SetProperty(x => x.AcceptedAt, now), cancellationToken) == 1;

            if (!used)
            {
                await transaction.RollbackAsync(cancellationToken);

                return false;
            }

            context.Members.Add(member);
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return true;
        });

        if (accepted)
        {
            // The row was written above; the tracked copy follows it without being written again.
            invitation.Accept(now);
            var entry = context.Entry(invitation);

            if (entry.State != EntityState.Detached)
            {
                entry.State = EntityState.Unchanged;
            }
        }

        return accepted;
    }
}
