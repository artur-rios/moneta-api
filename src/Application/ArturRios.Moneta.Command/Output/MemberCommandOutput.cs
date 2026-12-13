using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Command.Output;

/// <summary>A member after their role changed or their membership ended.</summary>
public class MemberCommandOutput : CommandOutput
{
    public Guid Id { get; init; }
    public Guid IdentityId { get; init; }
    public string? Name { get; init; }
    public string Email { get; init; } = string.Empty;
    public MemberRole Role { get; init; }
    public DateTimeOffset JoinedAt { get; init; }

    public static MemberCommandOutput From(Member member) => new()
    {
        Id = member.PublicId,
        IdentityId = member.HeimdallIdentityId,
        Name = member.Name,
        Email = member.Email,
        Role = member.Role,
        JoinedAt = member.JoinedAt
    };
}
