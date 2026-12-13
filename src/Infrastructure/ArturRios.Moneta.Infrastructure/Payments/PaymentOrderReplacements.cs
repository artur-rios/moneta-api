using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Payments;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Payments;

/// <summary>
///     <see cref="IPaymentOrders" /> on PostgreSQL: under the same lock on the seller's row as a connection
///     (<see cref="PaymentAccountConnections" />), each order is checked again against the accounts that serve it now,
///     and an order that changed has its entries deleted and written again in the Owner's order, since an order's
///     positions are unique.
/// </summary>
public sealed class PaymentOrderReplacements(AppDbContext context) : IPaymentOrders
{
    public async Task<PaymentOrderReplacement> ReplaceAsync(Seller seller, IReadOnlyList<PaymentOrderChange> orders,
        Guid actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var strategy = context.Database.CreateExecutionStrategy();

        return await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

            await context.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT id FROM seller WHERE id = {seller.Id} FOR UPDATE", cancellationToken);

            var active = await context.PaymentAccounts
                .Where(x => x.SellerId == seller.Id && x.State == PaymentAccountState.Active)
                .ToListAsync(cancellationToken);
            var entries = await context.PaymentOrderEntries.Include(x => x.PaymentAccount)
                .Where(x => x.SellerId == seller.Id)
                .ToListAsync(cancellationToken);
            var replaced = new List<(PaymentOrderChange Order, List<PaymentAccount> Accounts, ChangeEntry Change)>();

            foreach (var order in orders)
            {
                if (PaymentOrders.Check(order.Method, order.Currency, order.Accounts, active).Count > 0)
                {
                    await transaction.RollbackAsync(cancellationToken);

                    return PaymentOrderReplacement.Stale;
                }

                var current = entries.Where(x => x.Method == order.Method && x.Currency == order.Currency &&
                                                 x.PaymentAccount.State == PaymentAccountState.Active)
                    .OrderBy(x => x.Position)
                    .Select(x => x.PaymentAccount)
                    .ToList();
                List<PaymentAccount> wanted = [.. order.Accounts.Select(id => active.Single(x => x.PublicId == id))];

                if (PaymentOrders.Record(seller, order.Method, order.Currency, current, wanted, actor, now) is
                    { } change)
                {
                    replaced.Add((order, wanted, change));
                }
            }

            if (replaced.Count > 0)
            {
                context.PaymentOrderEntries.RemoveRange(entries.Where(entry =>
                    replaced.Any(x => x.Order.Method == entry.Method && x.Order.Currency == entry.Currency)));
                await context.SaveChangesAsync(cancellationToken);

                foreach (var (order, accounts, change) in replaced)
                {
                    context.PaymentOrderEntries.AddRange(
                        PaymentOrders.Place(seller.Id, order.Method, order.Currency, accounts));
                    context.ChangeEntries.Add(change);
                }

                await context.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            return PaymentOrderReplacement.Saved;
        });
    }
}
