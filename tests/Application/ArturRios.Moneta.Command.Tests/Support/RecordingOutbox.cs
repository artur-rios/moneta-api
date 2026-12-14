using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Email;

namespace ArturRios.Moneta.Command.Tests.Support;

/// <summary>Keeps every message queued, and every queued email tried.</summary>
public sealed class RecordingOutbox : IEmailOutbox
{
    public List<EmailMessage> Queued { get; } = [];

    public List<OutgoingEmail> Tried { get; } = [];

    public OutgoingEmail Queue(EmailMessage message)
    {
        Queued.Add(message);

        return new OutgoingEmail { To = message.To, ReplyTo = message.ReplyTo };
    }

    public Task TrySendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        Tried.Add(email);

        return Task.CompletedTask;
    }
}

/// <summary>Records the emails handed to the background sender.</summary>
public sealed class RecordingDispatcher : IEmailDispatcher
{
    public List<OutgoingEmail> Dispatched { get; } = [];

    public void Dispatch(OutgoingEmail email) => Dispatched.Add(email);
}
