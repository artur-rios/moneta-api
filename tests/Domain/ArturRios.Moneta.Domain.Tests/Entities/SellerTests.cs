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

    [UnitFact]
    public void GivenAnActiveSeller_WhenSuspended_ThenItIsSuspendedAndTheChangeIsRecordedWithWhoAndWhen()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        var admin = Guid.NewGuid();
        var later = s_now.AddDays(3);

        // When
        var changed = seller.ChangeState(SellerState.Suspended, admin, later);

        // Then
        Assert.True(changed);
        Assert.Equal(SellerState.Suspended, seller.State);
        var entry = Assert.Single(seller.Changes);
        Assert.Same(seller, entry.Seller);
        Assert.Equal(admin, entry.Actor);
        Assert.Equal(ChangeRecordKind.SellerState, entry.RecordKind);
        Assert.Equal(seller.PublicId, entry.RecordId);
        Assert.Equal("""{"state":"Active"}""", entry.Before);
        Assert.Equal("""{"state":"Suspended"}""", entry.After);
        Assert.Equal(later, entry.At);
    }

    [UnitFact]
    public void GivenASuspendedSeller_WhenReactivated_ThenItIsActiveAndTheChangeIsRecorded()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        seller.ChangeState(SellerState.Suspended, Guid.NewGuid(), s_now);

        // When
        var changed = seller.ChangeState(SellerState.Active, Guid.NewGuid(), s_now.AddDays(1));

        // Then
        Assert.True(changed);
        Assert.Equal(SellerState.Active, seller.State);
        Assert.Equal(2, seller.Changes.Count);
        Assert.Equal("""{"state":"Active"}""", seller.Changes[1].After);
    }

    [UnitTheory]
    [InlineData(SellerState.Active)]
    [InlineData(SellerState.Suspended)]
    public void GivenASellerAlreadyInAState_WhenMovedToIt_ThenNothingChangesOrIsRecorded(SellerState state)
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        seller.State = state;

        // When
        var changed = seller.ChangeState(state, Guid.NewGuid(), s_now);

        // Then
        Assert.False(changed);
        Assert.Equal(state, seller.State);
        Assert.Empty(seller.Changes);
    }

    [UnitFact]
    public void GivenAMember_WhenTheirRoleIsChanged_ThenItIsSavedAndRecordedWithWhoAndWhen()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        var member = Member.Create(seller, Guid.NewGuid(), "Ada", "ada@example.com", MemberRole.Admin, s_now);
        var owner = Guid.NewGuid();

        // When
        var changed = seller.ChangeRole(member, MemberRole.Owner, owner, s_now.AddHours(1));

        // Then
        Assert.True(changed);
        Assert.Equal(MemberRole.Owner, member.Role);
        var entry = Assert.Single(seller.Changes);
        Assert.Equal(ChangeRecordKind.Member, entry.RecordKind);
        Assert.Equal(member.PublicId, entry.RecordId);
        Assert.Equal(owner, entry.Actor);
        Assert.Equal("""{"role":"Admin"}""", entry.Before);
        Assert.Equal("""{"role":"Owner"}""", entry.After);
        Assert.Equal(s_now.AddHours(1), entry.At);
    }

    [UnitFact]
    public void GivenAMemberAlreadyInARole_WhenGivenIt_ThenNothingChangesOrIsRecorded()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        var member = Member.Create(seller, Guid.NewGuid(), "Ada", "ada@example.com", MemberRole.Viewer, s_now);

        // When
        var changed = seller.ChangeRole(member, MemberRole.Viewer, Guid.NewGuid(), s_now);

        // Then
        Assert.False(changed);
        Assert.Empty(seller.Changes);
    }

    [UnitFact]
    public void GivenAMember_WhenTheirMembershipEnds_ThenTheyAreNoLongerAMemberAndItIsRecorded()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        var stays = Member.Create(seller, Guid.NewGuid(), "Olga", "olga@example.com", MemberRole.Owner, s_now);
        var member = Member.Create(seller, Guid.NewGuid(), "Ada", "ada@example.com", MemberRole.Viewer, s_now);

        // When
        seller.EndMembership(member, stays.HeimdallIdentityId, s_now.AddDays(1));

        // Then
        Assert.Equal([stays], seller.Members);
        var entry = Assert.Single(seller.Changes);
        Assert.Equal(ChangeRecordKind.Member, entry.RecordKind);
        Assert.Equal(member.PublicId, entry.RecordId);
        Assert.Equal(stays.HeimdallIdentityId, entry.Actor);
        Assert.Equal("""{"role":"Viewer","email":"ada@example.com"}""", entry.Before);
        Assert.Null(entry.After);
        Assert.Equal(s_now.AddDays(1), entry.At);
    }

    [UnitFact]
    public void GivenNewSettings_WhenApplied_ThenTheyAreSavedAndRecordedBeforeAndAfter()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);
        var actor = Guid.NewGuid();

        // When
        var changed = seller.ChangeSettings(new SellerSettings(" Beta ", "US", "EIN 12-3456789", 45, 7, true), actor,
            s_now.AddDays(1));

        // Then
        Assert.True(changed);
        Assert.Equal("Beta", seller.Name);
        Assert.Equal("US", seller.Country);
        Assert.Equal("EIN 12-3456789", seller.TaxNumber);
        Assert.Equal(45, seller.SuspensionDays);
        Assert.Equal(7, seller.RetentionYears);
        Assert.True(seller.CustomerCouponCodes);
        var entry = Assert.Single(seller.Changes);
        Assert.Equal(ChangeRecordKind.Settings, entry.RecordKind);
        Assert.Equal(seller.PublicId, entry.RecordId);
        Assert.Equal(actor, entry.Actor);
        Assert.Equal(
            """{"name":"Alpha","country":"BR","taxNumber":null,"suspensionDays":30,"retentionYears":5,"customerCouponCodes":false}""",
            entry.Before);
        Assert.Equal(
            """{"name":"Beta","country":"US","taxNumber":"EIN 12-3456789","suspensionDays":45,"retentionYears":7,"customerCouponCodes":true}""",
            entry.After);
    }

    [UnitFact]
    public void GivenTheSameSettings_WhenApplied_ThenNothingIsRecorded()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);

        // When
        var changed = seller.ChangeSettings(new SellerSettings("Alpha", "BR", null, 30, 5, false), Guid.NewGuid(), s_now);

        // Then
        Assert.False(changed);
        Assert.Empty(seller.Changes);
    }

    [UnitFact]
    public void GivenABrazilianSellersTaxNumber_WhenApplied_ThenItIsStoredWithoutPunctuationAndABlankOneIsCleared()
    {
        // Given
        var seller = Seller.Create("Alpha", "BR", s_now);

        // When
        seller.ChangeSettings(new SellerSettings("Alpha", "BR", "11.222.333/0001-81", 30, 5, false), Guid.NewGuid(), s_now);
        var stored = seller.TaxNumber;
        seller.ChangeSettings(new SellerSettings("Alpha", "BR", "  ", 30, 5, false), Guid.NewGuid(), s_now);

        // Then
        Assert.Equal("11222333000181", stored);
        Assert.Null(seller.TaxNumber);
    }

    [UnitTheory]
    [InlineData(5, "2027-03-01T12:00:00Z", "2022-01-01T00:00:00Z")]
    [InlineData(5, "2027-01-01T00:00:00Z", "2022-01-01T00:00:00Z")]
    [InlineData(5, "2026-12-31T23:59:59Z", "2021-01-01T00:00:00Z")]
    [InlineData(10, "2027-03-01T12:00:00Z", "2017-01-01T00:00:00Z")]
    public void GivenARetentionPeriod_WhenItsCutoffIsTaken_ThenRecordsOfTheYearsBeforeItArePastIt(int years,
        string now, string cutoff)
    {
        // UC-42 step 1 (FR-CU-09): counted from the end of the year a record was made. With 5 years, what was made in
        // 2021 is kept through 2026 and deleted from 1 January 2027.
        var seller = Seller.Create("Shop", "BR", DateTimeOffset.Parse(now));
        seller.RetentionYears = years;

        Assert.Equal(DateTimeOffset.Parse(cutoff), seller.RetentionCutoff(DateTimeOffset.Parse(now)));
    }
}
