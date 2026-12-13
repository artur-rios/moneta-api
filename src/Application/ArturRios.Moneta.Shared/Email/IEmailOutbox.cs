using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Shared.Email;

/// <summary>
///     The emails Moneta sends (FR-EM-01): each is queued as an <see cref="OutgoingEmail" /> saved with the record it
///     reports, then tried at once and, while Hermes cannot take it, again by the sending job (NFR-16). A failure at
///     Hermes never undoes what the email reports.
/// </summary>
public interface IEmailOutbox
{
    /// <summary>How long a sender holds an email before the job may take it, should the sender stop half-way.</summary>
    static readonly TimeSpan LeaseLength = TimeSpan.FromMinutes(5);

    /// <summary>
    ///     A queued email for <paramref name="message" />, its subject and body encrypted, leased to the caller: save it
    ///     with the record it reports, then call <see cref="TrySendAsync" />.
    /// </summary>
    OutgoingEmail Queue(EmailMessage message);

    /// <summary>Hands a queued email to Hermes once, and saves what came of it. Never throws for Hermes' failures.</summary>
    Task TrySendAsync(OutgoingEmail email, CancellationToken cancellationToken);
}
