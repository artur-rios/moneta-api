using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Command.Output;

/// <summary>A seller, as one of its members sees it in their list (FR-AU-04).</summary>
public class SellerMembershipCommandOutput : CommandOutput
{
    public Guid SellerId { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Country { get; init; } = string.Empty;
    public SellerState State { get; init; }
    public MemberRole Role { get; init; }

    public static SellerMembershipCommandOutput From(Member member) => new()
    {
        SellerId = member.Seller.PublicId,
        Name = member.Seller.Name,
        Country = member.Seller.Country,
        State = member.Seller.State,
        Role = member.Role
    };
}
