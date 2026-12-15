using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Shared.Scheduling;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Command.Jobs;

/// <summary>UC-36 steps 1 and 2: issues and emails the receipts of the bills paid since its last run.</summary>
public sealed class IssueReceiptsJob(Receipts receipts, ILogger<IssueReceiptsJob> logger) : IScheduledJob
{
    public const int BatchSize = 50;

    public string Name => "issue-receipts";

    public async Task RunAsync(CancellationToken cancellationToken)
    {
        var due = await receipts.DueAsync(BatchSize, cancellationToken);
        var issued = 0;

        foreach (var bill in due)
        {
            if (await receipts.IssueAsync(bill, cancellationToken))
            {
                issued++;
            }
        }

        if (due.Count > 0)
        {
            logger.LogInformation("Issued {Issued} of {Count} receipts", issued, due.Count);
        }
    }
}
