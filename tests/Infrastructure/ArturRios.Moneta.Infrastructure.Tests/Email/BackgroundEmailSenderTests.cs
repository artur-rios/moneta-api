using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Infrastructure.Email;
using ArturRios.Moneta.Infrastructure.Tests.Support;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Infrastructure.Tests.Email;

/// <summary>UC-38 AF-01: queued emails handed to Hermes after the request that queued them has answered.</summary>
public class BackgroundEmailSenderTests : IAsyncDisposable
{
    private readonly AsyncFakeRepository<OutgoingEmail, long> _emails = new();
    private readonly GatedOutbox _outbox = new();
    private readonly RecordingLogger<BackgroundEmailSender> _logger = new();
    private readonly ServiceProvider _services;
    private readonly BackgroundEmailSender _sender;

    public BackgroundEmailSenderTests()
    {
        _services = new ServiceCollection()
            .AddSingleton<IAsyncRepository<OutgoingEmail, long>>(_emails)
            .AddScoped<IEmailOutbox>(_ => _outbox)
            .BuildServiceProvider();
        _sender = new BackgroundEmailSender(_services.GetRequiredService<IServiceScopeFactory>(), _logger);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        _outbox.Open();
        await _sender.StopAsync(CancellationToken.None);
        _sender.Dispose();
        await _services.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    private async Task<OutgoingEmail> SavedAsync(string to)
    {
        var email = OutgoingEmail.Create(to, null, "protected", DateTimeOffset.UnixEpoch);
        await _emails.CreateAsync(email, Token);

        return email;
    }

    private static async Task WaitUntil(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 500 && !condition(); attempt++)
        {
            await Task.Delay(10, TestContext.Current.CancellationToken);
        }
    }

    [UnitFact]
    public async Task GivenASavedEmail_WhenDispatched_ThenTheCallerGoesOnAtOnceAndHermesGetsItAfter()
    {
        await _sender.StartAsync(Token);
        var email = await SavedAsync("ada@example.com");

        _sender.Dispatch(email);

        // Hermes has not answered yet, and the caller is already back.
        await WaitUntil(() => _outbox.Started.Count == 1);
        Assert.Equal([email.Id], _outbox.Started);
        Assert.Empty(_outbox.Finished);
        _outbox.Open();
        await WaitUntil(() => _outbox.Finished.Count == 1);
        Assert.Equal([email.Id], _outbox.Finished);
    }

    [UnitFact]
    public async Task GivenAnEmailNoLongerSaved_WhenDispatched_ThenNothingIsSent()
    {
        _outbox.Open();
        await _sender.StartAsync(Token);
        var gone = OutgoingEmail.Create("gone@example.com", null, "protected", DateTimeOffset.UnixEpoch);
        gone.Id = 9_999;
        var kept = await SavedAsync("kept@example.com");

        _sender.Dispatch(gone);
        _sender.Dispatch(kept);

        await WaitUntil(() => _outbox.Finished.Count == 1);
        Assert.Equal([kept.Id], _outbox.Started);
    }

    [UnitFact]
    public async Task GivenASendThatFails_WhenTheNextEmailIsDispatched_ThenItIsStillSentAndTheFailureLogged()
    {
        _outbox.Open();
        var failing = await SavedAsync("failing@example.com");
        var next = await SavedAsync("next@example.com");
        _outbox.FailOn = failing.Id;
        await _sender.StartAsync(Token);

        _sender.Dispatch(failing);
        _sender.Dispatch(next);

        await WaitUntil(() => _outbox.Finished.Count == 1);
        Assert.Equal([next.Id], _outbox.Finished);
        Assert.Contains(_logger.Entries,
            entry => entry.Level == LogLevel.Error && entry.Message.Contains(failing.Id.ToString()));
    }

    /// <summary>An outbox whose sends wait until <see cref="Open" />, as a slow Hermes would.</summary>
    private sealed class GatedOutbox : IEmailOutbox
    {
        private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public List<long> Started { get; } = [];

        public List<long> Finished { get; } = [];

        public long? FailOn { get; set; }

        public void Open() => _gate.TrySetResult();

        public OutgoingEmail Queue(EmailMessage message) => throw new NotSupportedException();

        public async Task TrySendAsync(OutgoingEmail email, CancellationToken cancellationToken)
        {
            lock (Started)
            {
                Started.Add(email.Id);
            }

            await _gate.Task;

            if (email.Id == FailOn)
            {
                throw new InvalidOperationException("Hermes' client broke.");
            }

            lock (Finished)
            {
                Finished.Add(email.Id);
            }
        }
    }
}
