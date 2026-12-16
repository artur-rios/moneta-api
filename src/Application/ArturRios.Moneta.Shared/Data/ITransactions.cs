namespace ArturRios.Moneta.Shared.Data;

/// <summary>Runs several writes as one: all of them, or none.</summary>
public interface ITransactions
{
    /// <param name="work">The writes; returns <see langword="false" /> to undo them all.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>What <paramref name="work" /> returned, once committed or rolled back.</returns>
    Task<bool> RunAsync(Func<Task<bool>> work, CancellationToken cancellationToken);
}
