using System.Threading.Channels;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Email;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Infrastructure.Email;

/// <summary>
///     <see cref="IEmailDispatcher" /> as a hosted queue: each dispatched email is read again in a scope of its own and
///     handed to Hermes once, one at a time, after the request that queued it has answered. What it does not reach before
///     the process stops is sent by <see cref="SendQueuedEmailsJob" /> once the email's lease ends.
/// </summary>
public sealed class BackgroundEmailSender(IServiceScopeFactory scopes, ILogger<BackgroundEmailSender> logger)
    : BackgroundService, IEmailDispatcher
{
    private readonly Channel<long> _queue =
        Channel.CreateUnbounded<long>(new UnboundedChannelOptions { SingleReader = true });

    public void Dispatch(OutgoingEmail email) => _queue.Writer.TryWrite(email.Id);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var id in _queue.Reader.ReadAllAsync(stoppingToken))
            {
                await SendAsync(id, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Stopping: the emails left are the sending job's.
        }
    }

    private async Task SendAsync(long id, CancellationToken stoppingToken)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var emails = scope.ServiceProvider.GetRequiredService<IAsyncRepository<OutgoingEmail, long>>();

            if (await emails.Query().FirstOrDefaultAsync(x => x.Id == id, stoppingToken) is { } email)
            {
                await scope.ServiceProvider.GetRequiredService<IEmailOutbox>()
                    .TrySendAsync(email, CancellationToken.None);
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Queued email {EmailId} was not handed to Hermes; the sending job will send it",
                id);
        }
    }
}
