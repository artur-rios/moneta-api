using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Sellers;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Sellers;

/// <summary>
///     <see cref="ISellerInvitationAcceptance" /> on PostgreSQL, as heimdall-api accepts its scope-owner invitations: an
///     <c>UPDATE</c> whose condition is "still open" first, and the inserts only when it took. Under READ COMMITTED a
///     racing request waits on the row, re-reads it, finds it used, and writes nothing (UC-02 AF-06).
/// </summary>
public sealed class SellerInvitationAcceptance(AppDbContext context) : ISellerInvitationAcceptance
{
    public async Task<bool> TryAcceptAsync(SellerInvitation invitation, Seller seller, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var strategy = context.Database.CreateExecutionStrategy();

        var accepted = await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            var used = await context.SellerInvitations
                .Where(x => x.Id == invitation.Id && x.State == InvitationState.Open && x.ExpiresAt > now)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(x => x.State, InvitationState.Accepted)
                    .SetProperty(x => x.AcceptedAt, now), cancellationToken) == 1;

            if (!used)
            {
                await transaction.RollbackAsync(cancellationToken);

                return false;
            }

            context.Sellers.Add(seller);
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
