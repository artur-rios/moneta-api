using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Sellers;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Sellers;

/// <summary>
///     <see cref="IMembershipChanges" /> on PostgreSQL: each change locks the seller's row (<c>SELECT … FOR UPDATE</c>),
///     counts the Owners the seller would keep, and writes only when it keeps one. Two Owners demoting or removing each
///     other at once are serialized by the lock, so the second sees the first's change and is refused (FR-MB-09).
/// </summary>
public sealed class MembershipChanges(AppDbContext context) : IMembershipChanges
{
    public Task<MembershipChange> ChangeRoleAsync(Member member, MemberRole role, Guid actor, DateTimeOffset now,
        CancellationToken cancellationToken) =>
        UnderLockAsync(member, role == MemberRole.Owner, () =>
        {
            member.Seller.ChangeRole(member, role, actor, now);

            return Task.CompletedTask;
        }, cancellationToken);

    public Task<MembershipChange> EndAsync(Member member, Guid actor, DateTimeOffset now,
        CancellationToken cancellationToken) =>
        UnderLockAsync(member, false, async () =>
        {
            member.Seller.EndMembership(member, actor, now);
            context.Members.Remove(member);

            var former = await context.FormerMembers.FirstOrDefaultAsync(
                x => x.SellerId == member.SellerId && x.HeimdallIdentityId == member.HeimdallIdentityId,
                cancellationToken);

            if (former is null)
            {
                context.FormerMembers.Add(FormerMember.Create(member.Seller, member.HeimdallIdentityId, now));
            }
            else
            {
                former.EndedAt = now;
            }
        }, cancellationToken);

    private async Task<MembershipChange> UnderLockAsync(Member member, bool staysOwner, Func<Task> change,
        CancellationToken cancellationToken)
    {
        var strategy = context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT id FROM seller WHERE id = {member.SellerId} FOR UPDATE", cancellationToken);

            // Read after the lock, from the database: what other requests committed before it counts.
            var current = await context.Members.AsNoTracking()
                .Where(x => x.Id == member.Id).Select(x => (MemberRole?)x.Role).FirstOrDefaultAsync(cancellationToken);

            if (current is null)
            {
                await transaction.RollbackAsync(cancellationToken);

                return MembershipChange.Gone;
            }

            var otherOwners = await context.Members.CountAsync(
                x => x.SellerId == member.SellerId && x.Role == MemberRole.Owner && x.Id != member.Id,
                cancellationToken);

            if (otherOwners == 0 && !staysOwner && current == MemberRole.Owner)
            {
                await transaction.RollbackAsync(cancellationToken);

                return MembershipChange.LastOwner;
            }

            await change();
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return MembershipChange.Done;
        });
    }
}
