using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Customers;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Customers;

/// <summary>
///     <see cref="ICustomerSessions" /> on PostgreSQL, as <c>MemberInvitationAcceptance</c>: an <c>UPDATE</c> whose
///     condition is "unused and unexpired" uses the link, and the session is inserted only when it took, in one
///     transaction, so two requests with one link open one session (FR-AU-10).
/// </summary>
public sealed class CustomerSessions(AppDbContext context, CustomerSessionTokens tokens) : ICustomerSessions
{
    public async Task<string?> OpenAsync(SessionLink link, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var strategy = context.Database.CreateExecutionStrategy();
        var id = Guid.NewGuid();
        var token = tokens.Issue(id);

        var opened = await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            var used = await context.SessionLinks
                .Where(x => x.Id == link.Id && x.UsedAt == null && x.ExpiresAt > now)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.UsedAt, now), cancellationToken) == 1;

            if (!used)
            {
                await transaction.RollbackAsync(cancellationToken);

                return false;
            }

            context.CustomerSessions.Add(CustomerSession.Open(link.Customer, id, CustomerSessionTokens.Hash(token),
                now));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return true;
        });

        if (!opened)
        {
            return null;
        }

        // The row was written above; the tracked copy follows it without being written again.
        link.Use(now);
        var entry = context.Entry(link);

        if (entry.State != EntityState.Detached)
        {
            entry.State = EntityState.Unchanged;
        }

        return token;
    }
}
