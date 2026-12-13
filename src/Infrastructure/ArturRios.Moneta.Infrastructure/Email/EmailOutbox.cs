using System.Text.Json;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Secrets;
using Microsoft.Extensions.Logging;

namespace ArturRios.Moneta.Infrastructure.Email;

/// <summary>
///     <see cref="IEmailOutbox" /> over Hermes. The subject and body are kept encrypted under the master key while the
///     email waits, since they may carry a single-use link, and cleared once it is sent or given up.
/// </summary>
public sealed class EmailOutbox(
    IHermesClient hermes,
    ISecretProtector protector,
    IAsyncRepository<OutgoingEmail, long> emails,
    TimeProvider clock,
    ILogger<EmailOutbox> logger) : IEmailOutbox
{
    public OutgoingEmail Queue(EmailMessage message)
    {
        var now = clock.GetUtcNow();
        var content = protector.Protect(JsonSerializer.Serialize(new Content(message.Subject, message.Body)));
        var email = OutgoingEmail.Create(message.To, message.ReplyTo, content, now);
        email.Lease(now + IEmailOutbox.LeaseLength);

        return email;
    }

    public async Task TrySendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        if (email.State != OutgoingEmailState.Pending)
        {
            return;
        }

        var now = clock.GetUtcNow();

        if (Read(email) is not { } content)
        {
            logger.LogError("Queued email {EmailId} cannot be decrypted with the configured keys and was given up",
                email.PublicId);
            email.GiveUp(now);
        }
        else
        {
            var delivery = await hermes.SendEmailAsync(
                new EmailMessage(email.To, content.Subject, content.Body, email.ReplyTo), cancellationToken);

            switch (delivery.Outcome)
            {
                case EmailDeliveryOutcome.Accepted:
                    email.MarkSent(clock.GetUtcNow());
                    break;
                case EmailDeliveryOutcome.RetryLater:
                    email.Defer(clock.GetUtcNow(), delivery.RetryAfter);
                    break;
                default:
                    logger.LogWarning("Hermes refused queued email {EmailId} (HTTP {Status}); it was given up",
                        email.PublicId, delivery.StatusCode);
                    email.GiveUp(clock.GetUtcNow());
                    break;
            }
        }

        var saved = await emails.UpdateAsync(email, cancellationToken);

        if (!saved.Success)
        {
            logger.LogError("Queued email {EmailId}'s attempt was not saved: {Errors}", email.PublicId,
                string.Join("; ", saved.Errors));
        }
    }

    private Content? Read(OutgoingEmail email)
    {
        try
        {
            return JsonSerializer.Deserialize<Content>(protector.Unprotect(email.ProtectedContent));
        }
        catch (Exception exception) when (exception is SecretUnreadableException or JsonException)
        {
            return null;
        }
    }

    private sealed record Content(string Subject, string Body);
}
