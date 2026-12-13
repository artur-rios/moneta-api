using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     An invitation to join a seller in a role, sent by one of its Owners (UC-04, System Requirements Document §4.3). Its
///     link carries a single-use token, of which only the hash is kept.
/// </summary>
public class MemberInvitation : Invitation
{
    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    /// <summary>The role the person gets on accepting.</summary>
    public MemberRole Role { get; init; }

    public static MemberInvitation Create(Seller seller, string email, MemberRole role, byte[] tokenHash,
        HeimdallInvitationResult heimdallResult, Guid invitedBy, DateTimeOffset now) => new()
        {
            Seller = seller,
            SellerId = seller.Id,
            Email = Normalize(email),
            Role = role,
            TokenHash = tokenHash,
            HeimdallResult = heimdallResult,
            InvitedBy = invitedBy,
            CreatedAt = now,
            ExpiresAt = now + Lifetime
        };
}
