using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Payments;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Payments;

/// <summary>
///     <see cref="IPaymentAccountConnections" /> on PostgreSQL: the seller's row is locked (<c>SELECT … FOR UPDATE</c>)
///     while the company is checked again and the orders are read and extended, so two connections at once neither both
///     pass FR-PA-02 nor take the same place in an order; replacing and removing an account take the same lock, and
///     the orders follow it.
/// </summary>
public sealed class PaymentAccountConnections(AppDbContext context) : IPaymentAccountConnections
{
    public async Task<PaymentAccountConnection> ConnectAsync(PaymentAccount account,
        CancellationToken cancellationToken)
    {
        var strategy = context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            var sellerId = account.Seller.Id;

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT id FROM seller WHERE id = {sellerId} FOR UPDATE", cancellationToken);

            if (await context.PaymentAccounts.AnyAsync(x => x.SellerId == sellerId && x.Company == account.Company &&
                                                            x.State == PaymentAccountState.Active, cancellationToken))
            {
                await transaction.RollbackAsync(cancellationToken);

                return PaymentAccountConnection.CompanyTaken;
            }

            var existing = await context.PaymentOrderEntries.AsNoTracking()
                .Where(x => x.SellerId == sellerId)
                .ToListAsync(cancellationToken);

            context.PaymentAccounts.Add(account);
            context.PaymentOrderEntries.AddRange(PaymentOrders.Append(account, existing)
                .Select(entry => new PaymentOrderEntry
                {
                    SellerId = sellerId,
                    Method = entry.Method,
                    Currency = entry.Currency,
                    PaymentAccount = account,
                    Position = entry.Position
                }));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return PaymentAccountConnection.Connected;
        });
    }

    public async Task<bool> ChangeAsync(Seller seller, Guid accountId, Action<PaymentAccount> change,
        CancellationToken cancellationToken)
    {
        var strategy = context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT id FROM seller WHERE id = {seller.Id} FOR UPDATE", cancellationToken);

            var account = await context.PaymentAccounts.Include(x => x.Seller)
                .SingleOrDefaultAsync(x => x.SellerId == seller.Id && x.PublicId == accountId &&
                                           x.State == PaymentAccountState.Active, cancellationToken);

            if (account is null)
            {
                await transaction.RollbackAsync(cancellationToken);

                return false;
            }

            change(account);

            var entries = await context.PaymentOrderEntries.Include(x => x.PaymentAccount)
                .Where(x => x.SellerId == seller.Id)
                .ToListAsync(cancellationToken);

            if (account.State == PaymentAccountState.Removed)
            {
                context.PaymentOrderEntries.RemoveRange(entries.Where(x => x.PaymentAccountId == account.Id));
            }
            else
            {
                var (stale, added) = PaymentOrders.Follow(account, entries);
                context.PaymentOrderEntries.RemoveRange(stale);
                context.PaymentOrderEntries.AddRange(added);
            }

            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);

            return true;
        });
    }
}
