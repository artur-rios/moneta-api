using ArturRios.Moneta.Data.Configuration;
using ArturRios.Moneta.Shared.Data;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Infrastructure.Data;

/// <summary><see cref="ITransactions" /> on the request's context: the repositories' saves join the transaction.</summary>
public sealed class Transactions(AppDbContext context) : ITransactions
{
    public async Task<bool> RunAsync(Func<Task<bool>> work, CancellationToken cancellationToken)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        if (await work())
        {
            await transaction.CommitAsync(cancellationToken);

            return true;
        }

        await transaction.RollbackAsync(cancellationToken);

        return false;
    }
}
