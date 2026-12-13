using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     An invitation to create a seller and become its first Owner, sent by the platform admin (UC-01, System
///     Requirements Document §4.3). Its link carries a single-use token, of which only the hash is kept.
/// </summary>
public class SellerInvitation : Invitation
{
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
}
