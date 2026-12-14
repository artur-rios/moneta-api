using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Shared.Email;

/// <summary>
///     Hands a queued email, already saved, to Hermes in the background, so the request that queued it answers without
///     waiting for Hermes (UC-38 AF-01: a customer's answer must take no longer than a stranger's). Should the process
///     stop first, the email's lease runs out and the sending job sends it (NFR-16).
/// </summary>
public interface IEmailDispatcher
{
    /// <summary>Takes <paramref name="email" /> for sending; returns at once, and never throws.</summary>
    void Dispatch(OutgoingEmail email);
}
