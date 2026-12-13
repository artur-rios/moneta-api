using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Domain.Tests.Entities;

public class SellerTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 13, 12, 0, 0, TimeSpan.Zero);

    [UnitFact]
    public void GivenANameAndCountry_WhenASellerIsCreated_ThenItIsActiveWithTheDefaultsAndNothingOfItsOwn()
    {
        // Given / When
        var seller = Seller.Create("  Ada's Shop ", "br", s_now);

        // Then
        Assert.Equal("Ada's Shop", seller.Name);
        Assert.Equal("BR", seller.Country);
        Assert.Equal(SellerState.Active, seller.State);
        Assert.Null(seller.TaxNumber);
        Assert.Equal(30, seller.SuspensionDays);
        Assert.Equal(5, seller.RetentionYears);
        Assert.False(seller.CustomerCouponCodes);
        Assert.False(seller.InvoicesOn);
        Assert.Equal(1, seller.NextReceiptNumber);
        Assert.Equal(s_now, seller.CreatedAt);
        Assert.NotEqual(Guid.Empty, seller.PublicId);
    }

    [UnitFact]
    public void GivenASeller_WhenItsFirstOwnerIsAdded_ThenTheOwnerIsAMemberOfIt()
    {
        // Given
        var seller = Seller.Create("Shop", "US", s_now);
        var identity = Guid.NewGuid();

        // When
        var owner = Member.Create(seller, identity, "Ada", " Ada@Example.com ", MemberRole.Owner, s_now);

        // Then
        Assert.Same(seller, owner.Seller);
        Assert.Equal(identity, owner.HeimdallIdentityId);
        Assert.Equal("Ada", owner.Name);
        Assert.Equal("ada@example.com", owner.Email);
        Assert.Equal(MemberRole.Owner, owner.Role);
        Assert.Equal(s_now, owner.JoinedAt);
        Assert.NotEqual(Guid.Empty, owner.PublicId);
    }

    [UnitFact]
    public void GivenAMember_WhenHeimdallsProfileIsCopied_ThenTheNameAndEmailFollowIt()
    {
        // Given
        var member = Member.Create(Seller.Create("Shop", "US", s_now), Guid.NewGuid(), "Ada", "ada@example.com",
            MemberRole.Admin, s_now);

        // When
        var changed = member.CopyProfile(" ", "Ada.L@Example.com");

        // Then
        Assert.True(changed);
        Assert.Null(member.Name);
        Assert.Equal("ada.l@example.com", member.Email);
        Assert.False(member.CopyProfile(null, "ada.l@example.com"));
    }

    [UnitTheory]
    [InlineData("BR", true)]
    [InlineData("US", true)]
    [InlineData("AQ", true)]
    [InlineData("br", false)]
    [InlineData("XK", false)]
    [InlineData("ZZ", false)]
    [InlineData("EU", false)]
    [InlineData("BRA", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void GivenACode_WhenCheckedAsACountry_ThenOnlyAssignedUpperCaseCodesAreKnown(string? code, bool known)
    {
        // Given / When / Then
        Assert.Equal(known, Countries.IsKnown(code));
    }
}
