using ArturRios.Mediator.Query;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Query.Output;

/// <summary>The sellers a person is a member of, by name (FR-AU-04).</summary>
public class SellerMembershipsQueryOutput : QueryOutput
{
    public IReadOnlyList<SellerMembershipQueryOutput> Sellers { get; init; } = [];
}

/// <summary>A seller the person is a member of, and their role in it.</summary>
public class SellerMembershipQueryOutput
{
    public Guid SellerId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Country { get; init; } = string.Empty;
    public SellerState State { get; init; }
    public MemberRole Role { get; init; }
}
