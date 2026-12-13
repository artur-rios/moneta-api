using ArturRios.Mediator.Query;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Query.Output;

/// <summary>A seller's members by name, and its open member invitations, newest first (FR-MB-03).</summary>
public class MembersQueryOutput : QueryOutput
{
    public IReadOnlyList<MemberQueryOutput> Members { get; init; } = [];

    public IReadOnlyList<MemberInvitationQueryOutput> Invitations { get; init; } = [];
}

/// <summary>A member: their name and email as Heimdall last gave them, and their role.</summary>
public class MemberQueryOutput
{
    public Guid Id { get; init; }
    public Guid IdentityId { get; init; }
    public string? Name { get; init; }
    public string Email { get; init; } = string.Empty;
    public MemberRole Role { get; init; }
    public DateTimeOffset JoinedAt { get; init; }
}

/// <summary>An open member invitation, and whether Moneta's email for it has gone (UC-04 AF-06).</summary>
public class MemberInvitationQueryOutput
{
    public Guid Id { get; init; }
    public string Email { get; init; } = string.Empty;
    public MemberRole Role { get; init; }
    public HeimdallInvitationResult HeimdallResult { get; init; }
    public OutgoingEmailState? EmailState { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset ExpiresAt { get; init; }
}
