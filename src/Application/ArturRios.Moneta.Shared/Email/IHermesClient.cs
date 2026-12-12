namespace ArturRios.Moneta.Shared.Email;

/// <summary>
///     Hermes, through one typed client (IR-06): the e-mails Moneta sends go out under Moneta's API key, whose sender
///     Hermes sets.
/// </summary>
public interface IHermesClient
{
    /// <summary>Hands one message to Hermes. Never throws for Hermes' own failures: they come back as the outcome.</summary>
    Task<EmailDelivery> SendEmailAsync(EmailMessage message, CancellationToken cancellationToken);

    /// <summary>Hermes' health, as a <c>HealthStatuses</c> value, for the detailed health check.</summary>
    Task<string> CheckReadinessAsync(CancellationToken cancellationToken);
}

/// <summary>One message: a recipient, a single-line subject, a body, and where replies go (the seller's address).</summary>
public sealed record EmailMessage(string To, string Subject, string Body, string? ReplyTo = null);

public enum EmailDeliveryOutcome
{
    /// <summary>Hermes accepted the message for delivery.</summary>
    Accepted,

    /// <summary>Hermes was unreachable, failed, or a sending limit was reached: send it again later (NFR-16).</summary>
    RetryLater,

    /// <summary>Hermes refused the message itself or Moneta's key: sending it again will not help.</summary>
    Refused
}

/// <summary>What became of a message: the outcome, Hermes' status (0 when none came), and how long it asked to wait.</summary>
public sealed record EmailDelivery(EmailDeliveryOutcome Outcome, int StatusCode, TimeSpan? RetryAfter);
