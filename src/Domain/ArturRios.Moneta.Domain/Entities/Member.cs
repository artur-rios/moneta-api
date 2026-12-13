using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A person's membership of a seller, in a role (System Requirements Document §4.4). The person is Heimdall's; their
///     name and email are copied from Heimdall.
/// </summary>
public class Member : Entity<long>
{
    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    /// <summary>Heimdall's public identity of the person.</summary>
    public Guid HeimdallIdentityId { get; init; }

    public string? Name { get; private set; }

    /// <summary>Trimmed and lowercased, as invitations compare addresses.</summary>
    public string Email { get; private set; } = string.Empty;

    public MemberRole Role { get; set; }

    public DateTimeOffset JoinedAt { get; init; }

    public static Member Create(Seller seller, Guid heimdallIdentityId, string? name, string email, MemberRole role,
        DateTimeOffset now)
    {
        var member = new Member
        {
            Seller = seller,
            HeimdallIdentityId = heimdallIdentityId,
            Role = role,
            JoinedAt = now
        };
        member.CopyProfile(name, email);
        seller.Members.Add(member);

        return member;
    }

    /// <summary>Copies the person's name and email from Heimdall; whether either changed.</summary>
    public bool CopyProfile(string? name, string email)
    {
        var copiedName = string.IsNullOrWhiteSpace(name) ? null : name.Trim();
        var copiedEmail = SellerInvitation.Normalize(email);

        if (copiedName == Name && copiedEmail == Email)
        {
            return false;
        }

        Name = copiedName;
        Email = copiedEmail;

        return true;
    }
}
