using System.ComponentModel.DataAnnotations;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     An invitation to create a seller and become its first Owner, sent by the platform admin (UC-01, System
///     Requirements Document §4.3). Its link carries a single-use token, of which only the hash is kept.
/// </summary>
public class SellerInvitation : Entity<long>
{
    /// <summary>How long the link works (FR-PL-03).</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(7);

    /// <summary>The longest address accepted, as RFC 5321 allows.</summary>
    public const int EmailMaxLength = 254;

    public Guid PublicId { get; init; } = Guid.NewGuid();

    /// <summary>The address invited, trimmed and lowercased.</summary>
    [MaxLength(EmailMaxLength)]
    public string Email { get; init; } = string.Empty;

    /// <summary>The SHA-256 of the link's token; the token itself is never stored.</summary>
    public byte[] TokenHash { get; init; } = [];

    /// <summary>The written state; read <see cref="StateAt" /> for one that knows about expiry.</summary>
    public InvitationState State { get; private set; } = InvitationState.Open;

    public HeimdallInvitationResult HeimdallResult { get; init; }

    /// <summary>Heimdall's identity of the platform admin who sent it.</summary>
    public Guid InvitedBy { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset? AcceptedAt { get; private set; }

    public DateTimeOffset? RevokedAt { get; private set; }

    /// <summary>The invitation email, queued for Hermes.</summary>
    public long? OutgoingEmailId { get; set; }

    public OutgoingEmail? OutgoingEmail { get; set; }

    public static SellerInvitation Create(string email, byte[] tokenHash, HeimdallInvitationResult heimdallResult,
        Guid invitedBy, DateTimeOffset now) => new()
        {
            Email = Normalize(email),
            TokenHash = tokenHash,
            HeimdallResult = heimdallResult,
            InvitedBy = invitedBy,
            CreatedAt = now,
            ExpiresAt = now + Lifetime
        };

    /// <summary>How addresses are compared and kept: trimmed and lowercased.</summary>
    public static string Normalize(string email) => email.Trim().ToLowerInvariant();

    /// <summary>The state at <paramref name="now" />: an open invitation past its expiry is expired.</summary>
    public InvitationState StateAt(DateTimeOffset now) =>
        State == InvitationState.Open && now >= ExpiresAt ? InvitationState.Expired : State;

    /// <summary>
    ///     Revokes the invitation if it is open (FR-PL-05). Returns the state it was in: <see cref="InvitationState.Open" />
    ///     when it was revoked, anything else when nothing changed (UC-01 AF-08).
    /// </summary>
    public InvitationState Revoke(DateTimeOffset now)
    {
        var current = StateAt(now);

        if (current == InvitationState.Open)
        {
            State = InvitationState.Revoked;
            RevokedAt = now;
        }

        return current;
    }

    /// <summary>
    ///     Writes <see cref="InvitationState.Expired" /> on an open invitation past its expiry, so the address may be
    ///     invited again: the database allows one open invitation per address.
    /// </summary>
    public void Expire(DateTimeOffset now)
    {
        if (StateAt(now) == InvitationState.Expired)
        {
            State = InvitationState.Expired;
        }
    }

    /// <summary>Records that the invitation was used.</summary>
    public void Accept(DateTimeOffset now)
    {
        State = InvitationState.Accepted;
        AcceptedAt = now;
    }
}
