using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Shared.Customers;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Customers;

/// <summary>
///     <see cref="ICustomerSessionResolver" /> on PostgreSQL: a token of ours that names an open session of a customer
///     not deleted (FR-AU-10 to FR-AU-12). A session idle for longer than <c>MONETA_CUSTOMER_SESSION_IDLE_MINUTES</c> is
///     ended (FR-AU-11); an open one records its last request at most once a minute, so requests do not each write.
/// </summary>
public sealed class CustomerSessionResolver(
    AppDbContext context,
    CustomerSessionTokens tokens,
    CustomerSessionLimits limits,
    TimeProvider clock) : ICustomerSessionResolver
{
    private static readonly TimeSpan s_lastSeenGranularity = TimeSpan.FromMinutes(1);

    public async Task<CustomerSessionOwner?> ResolveAsync(string token, CancellationToken cancellationToken)
    {
        if (await tokens.ReadAsync(token) is not { } sessionId)
        {
            return null;
        }

        var hash = CustomerSessionTokens.Hash(token);
        var session = await context.CustomerSessions.AsNoTracking()
            .Where(x => x.PublicId == sessionId && x.TokenHash == hash && x.EndedAt == null &&
                        x.Customer.DeletedAt == null)
            .Select(x => new
            {
                x.Id,
                x.LastSeenAt,
                Customer = x.Customer.PublicId,
                Seller = x.Customer.Seller.PublicId
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (session is null)
        {
            return null;
        }

        var now = clock.GetUtcNow();

        if (now >= session.LastSeenAt + limits.IdleTimeout)
        {
            await context.CustomerSessions.Where(x => x.Id == session.Id && x.EndedAt == null)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.EndedAt, now), cancellationToken);

            return null;
        }

        if (now - session.LastSeenAt >= s_lastSeenGranularity)
        {
            await context.CustomerSessions.Where(x => x.Id == session.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(x => x.LastSeenAt, now), cancellationToken);
        }

        return new CustomerSessionOwner(sessionId, session.Customer, session.Seller);
    }
}
