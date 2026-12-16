using System.ComponentModel.DataAnnotations;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     An email waiting for Hermes, or sent through it (FR-EM-01). A failure at Hermes never undoes what the email
///     reports: the email waits here and is tried again (NFR-16). Its subject and body may carry a single-use link,
///     so they are kept encrypted under the master key, and cleared once the email is sent or given up.
/// </summary>
public class OutgoingEmail : Entity<long>
{
    /// <summary>How long an email keeps being tried: an invitation's life.</summary>
    public static readonly TimeSpan GiveUpAfter = TimeSpan.FromDays(7);

    private static readonly TimeSpan[] s_backoff =
    [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(15), TimeSpan.FromHours(1)
    ];

    public Guid PublicId { get; init; } = Guid.NewGuid();

    [MaxLength(SellerInvitation.EmailMaxLength)]
    public string To { get; init; } = string.Empty;

    /// <summary>Where replies go, such as a seller's address.</summary>
    [MaxLength(SellerInvitation.EmailMaxLength)]
    public string? ReplyTo { get; init; }

    /// <summary>The subject and body, encrypted (ISecretProtector); empty once sent or given up.</summary>
    public string ProtectedContent { get; set; } = string.Empty;

    public OutgoingEmailState State { get; private set; } = OutgoingEmailState.Pending;

    public int Attempts { get; private set; }

    public DateTimeOffset NextAttemptAt { get; private set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? SentAt { get; private set; }

    public static OutgoingEmail Create(string to, string? replyTo, string protectedContent, DateTimeOffset now) => new()
    {
        To = to,
        ReplyTo = replyTo,
        ProtectedContent = protectedContent,
        CreatedAt = now,
        NextAttemptAt = now
    };

    /// <summary>
    ///     Holds the email back until <paramref name="until" />, while one sender works on it, so the sending job does not
    ///     take it too. The attempt's outcome sets the next attempt in its place.
    /// </summary>
    public void Lease(DateTimeOffset until) => NextAttemptAt = until;

    /// <summary>Hermes accepted it.</summary>
    public void MarkSent(DateTimeOffset now)
    {
        Attempts++;
        State = OutgoingEmailState.Sent;
        SentAt = now;
        ProtectedContent = string.Empty;
    }

    /// <summary>
    ///     Hermes could not take it now: try again after the backoff, or after <paramref name="retryAfter" /> when Hermes
    ///     asked for longer; give it up once it has waited <see cref="GiveUpAfter" />.
    /// </summary>
    public void Defer(DateTimeOffset now, TimeSpan? retryAfter)
    {
        Attempts++;

        if (now - CreatedAt >= GiveUpAfter)
        {
            GiveUp(now, countAttempt: false);
            return;
        }

        var backoff = s_backoff[Math.Min(Attempts, s_backoff.Length) - 1];
        NextAttemptAt = now + (retryAfter is { } asked && asked > backoff ? asked : backoff);
    }

    /// <summary>Hermes refused it: sending it again will not help.</summary>
    public void GiveUp(DateTimeOffset now) => GiveUp(now, countAttempt: true);

    private void GiveUp(DateTimeOffset now, bool countAttempt)
    {
        if (countAttempt)
        {
            Attempts++;
        }

        State = OutgoingEmailState.GivenUp;
        NextAttemptAt = now;
        ProtectedContent = string.Empty;
    }
}
