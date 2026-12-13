using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Payments;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Payments;

/// <summary>
///     <see cref="IPaymentAccountConnections" /> on PostgreSQL: the seller's row is locked (<c>SELECT … FOR UPDATE</c>)
///     while the company is checked again and the orders are read and extended, so two connections at once neither both
///     pass FR-PA-02 nor take the same place in an order.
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
}
