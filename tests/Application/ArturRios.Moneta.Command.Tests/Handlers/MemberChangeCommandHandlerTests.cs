using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class MemberChangeCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly AsyncFakeRepository<FormerMember, long> _formerMembers = new();
    private readonly Mock<IMembershipChanges> _changes = new();
    private readonly Seller _seller;
    private readonly Guid _owner = Guid.NewGuid();

    public MemberChangeCommandHandlerTests()
    {
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        _changes
            .Setup(x => x.ChangeRoleAsync(It.IsAny<Member>(), It.IsAny<MemberRole>(), It.IsAny<Guid>(),
                It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback<Member, MemberRole, Guid, DateTimeOffset, CancellationToken>((member, role, actor, now, _) =>
                member.Seller.ChangeRole(member, role, actor, now))
            .ReturnsAsync(MembershipChange.Done);
        _changes
            .Setup(x => x.EndAsync(It.IsAny<Member>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(),
                It.IsAny<CancellationToken>()))
            .Callback<Member, Guid, DateTimeOffset, CancellationToken>((member, actor, now, _) =>
                member.Seller.EndMembership(member, actor, now))
            .ReturnsAsync(MembershipChange.Done);
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private SellerAccess Access() => new(_members, _formerMembers);

    private ChangeMemberRoleCommandHandler ChangeRole() =>
        new(Access(), _members, _changes.Object, new ChangeMemberRoleCommandValidator(), _clock);

    private RemoveMemberCommandHandler Remove() => new(Access(), _members, _changes.Object, _clock);

    private LeaveSellerCommandHandler Leave() => new(Access(), _changes.Object, _clock);

    private async Task<Member> MemberAsync(MemberRole role, Guid? identity = null, Seller? seller = null)
    {
        var member = Member.Create(seller ?? _seller, identity ?? Guid.NewGuid(), "Someone",
            $"{Guid.NewGuid():N}@example.com", role, _clock.GetUtcNow().AddDays(-1));
        await _members.CreateAsync(member, Token);

        return member;
    }

    private async Task<Member> OwnerAndMemberAsync(MemberRole role)
    {
        await MemberAsync(MemberRole.Owner, _owner);

        return await MemberAsync(role);
    }

    private ChangeMemberRoleCommand RoleCommand(Member member, string? role, Guid? caller = null) => new()
    {
        Role = role,
        SellerId = _seller.PublicId,
        MemberId = member.PublicId,
        ActingIdentityId = caller ?? _owner
    };

    private RemoveMemberCommand RemoveCommand(Guid memberId, Guid? caller = null) => new()
    {
        SellerId = _seller.PublicId,
        MemberId = memberId,
        ActingIdentityId = caller ?? _owner
    };

    private void NothingChanged()
    {
        _changes.Verify(x => x.ChangeRoleAsync(It.IsAny<Member>(), It.IsAny<MemberRole>(), It.IsAny<Guid>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
        _changes.Verify(x => x.EndAsync(It.IsAny<Member>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [UnitTheory]
    [InlineData("Owner", MemberRole.Owner)]
    [InlineData(" viewer ", MemberRole.Viewer)]
    public async Task GivenAnOwner_WhenTheyChangeAMembersRole_ThenItIsSaved(string role, MemberRole expected)
    {
        // Given
        var member = await OwnerAndMemberAsync(MemberRole.Admin);

        // When
        var result = await ChangeRole().HandleAsync(RoleCommand(member, role), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([MemberMessages.RoleChanged], result.Messages);
        Assert.Equal(member.PublicId, result.Data!.Id);
        Assert.Equal(expected, result.Data.Role);
        _changes.Verify(x => x.ChangeRoleAsync(member, expected, _owner, _clock.GetUtcNow(),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [UnitTheory]
    [InlineData(null, MemberMessages.RoleRequired)]
    [InlineData("Boss", MemberMessages.RoleInvalid)]
    [InlineData("2", MemberMessages.RoleInvalid)]
    public async Task GivenABadRole_WhenAnOwnerChangesIt_ThenItIsRefusedWithTheFieldError(string? role, string error)
    {
        // Given
        var member = await OwnerAndMemberAsync(MemberRole.Admin);

        // When
        var result = await ChangeRole().HandleAsync(RoleCommand(member, role), Token);

        // Then
        Assert.Equal([error], result.Errors);
        NothingChanged();
    }

    [UnitTheory]
    [InlineData(MemberRole.Admin)]
    [InlineData(MemberRole.Viewer)]
    public async Task GivenAnAdminOrViewer_WhenTheyChangeARoleOrRemoveAMember_ThenTheirRoleForbidsIt(MemberRole role)
    {
        // Given
        var caller = Guid.NewGuid();
        await MemberAsync(role, caller);
        var member = await OwnerAndMemberAsync(MemberRole.Viewer);

        // When
        var changed = await ChangeRole().HandleAsync(RoleCommand(member, "Admin", caller), Token);
        var removed = await Remove().HandleAsync(RemoveCommand(member.PublicId, caller), Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], changed.Errors);
        Assert.Equal([SellerAccessMessages.RoleForbids], removed.Errors);
        NothingChanged();
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenItsOwnerChangesARoleOrRemovesAMember_ThenItIsReadOnly()
    {
        // Given
        _seller.State = SellerState.Suspended;
        var member = await OwnerAndMemberAsync(MemberRole.Viewer);

        // When
        var changed = await ChangeRole().HandleAsync(RoleCommand(member, "Admin"), Token);
        var removed = await Remove().HandleAsync(RemoveCommand(member.PublicId), Token);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], changed.Errors);
        Assert.Equal([SellerAccessMessages.Suspended], removed.Errors);
        NothingChanged();
    }

    [UnitFact]
    public async Task GivenAMemberOfAnotherSellerOrNone_WhenAnOwnerChangesOrRemovesThem_ThenTheMemberIsNotFound()
    {
        // Given
        await MemberAsync(MemberRole.Owner, _owner);
        var elsewhere = await MemberAsync(MemberRole.Viewer, seller: Seller.Create("Beta", "US", _clock.GetUtcNow()));

        // When
        var changed = await ChangeRole().HandleAsync(RoleCommand(elsewhere, "Admin"), Token);
        var removed = await Remove().HandleAsync(RemoveCommand(Guid.NewGuid()), Token);

        // Then
        Assert.Equal([MemberMessages.NotFound], changed.Errors);
        Assert.Equal([MemberMessages.NotFound], removed.Errors);
        NothingChanged();
    }

    [UnitFact]
    public async Task GivenSomeoneNotAMember_WhenTheyChangeARole_ThenTheSellerIsAsIfItDidNotExist()
    {
        // Given
        var member = await OwnerAndMemberAsync(MemberRole.Viewer);

        // When
        var result = await ChangeRole().HandleAsync(RoleCommand(member, "Admin", Guid.NewGuid()), Token);

        // Then
        Assert.Equal([SellerAccessMessages.NotFound], result.Errors);
    }

    [UnitTheory]
    [InlineData(MembershipChange.LastOwner, MemberMessages.LastOwner)]
    [InlineData(MembershipChange.Gone, MemberMessages.NotFound)]
    public async Task GivenTheChangeCannotBeMade_WhenARoleIsChangedOrAMemberRemovedOrLeaves_ThenItSaysWhy(
        MembershipChange outcome, string error)
    {
        // Given
        var member = await OwnerAndMemberAsync(MemberRole.Owner);
        _changes.Reset();
        _changes.Setup(x => x.ChangeRoleAsync(It.IsAny<Member>(), It.IsAny<MemberRole>(), It.IsAny<Guid>(),
            It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(outcome);
        _changes.Setup(x => x.EndAsync(It.IsAny<Member>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(outcome);

        // When
        var changed = await ChangeRole().HandleAsync(RoleCommand(member, "Viewer"), Token);
        var removed = await Remove().HandleAsync(RemoveCommand(member.PublicId), Token);
        var left = await Leave().HandleAsync(new LeaveSellerCommand
        {
            SellerId = _seller.PublicId,
            ActingIdentityId = _owner
        }, Token);

        // Then
        Assert.Equal([error], changed.Errors);
        Assert.Equal([error], removed.Errors);
        Assert.Equal([error], left.Errors);
    }

    [UnitFact]
    public async Task GivenAnOwner_WhenTheyRemoveAMember_ThenTheMembershipEnds()
    {
        // Given
        var member = await OwnerAndMemberAsync(MemberRole.Viewer);

        // When
        var result = await Remove().HandleAsync(RemoveCommand(member.PublicId), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([MemberMessages.Removed], result.Messages);
        Assert.Equal(member.PublicId, result.Data!.Id);
        _changes.Verify(x => x.EndAsync(member, _owner, _clock.GetUtcNow(), It.IsAny<CancellationToken>()),
            Times.Once);
        Assert.DoesNotContain(member, _seller.Members);
    }

    [UnitTheory]
    [InlineData(MemberRole.Owner, SellerState.Active)]
    [InlineData(MemberRole.Admin, SellerState.Active)]
    [InlineData(MemberRole.Viewer, SellerState.Suspended)]
    public async Task GivenAnyMember_WhenTheyLeave_ThenTheirMembershipEndsEvenIfTheSellerIsSuspended(MemberRole role,
        SellerState state)
    {
        // Given
        _seller.State = state;
        var person = Guid.NewGuid();
        await MemberAsync(MemberRole.Owner, _owner);
        var member = await MemberAsync(role, person);

        // When
        var result = await Leave().HandleAsync(new LeaveSellerCommand
        {
            SellerId = _seller.PublicId,
            ActingIdentityId = person
        }, Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([MemberMessages.Left], result.Messages);
        _changes.Verify(x => x.EndAsync(member, person, _clock.GetUtcNow(), It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [UnitFact]
    public async Task GivenSomeoneNotAMember_WhenTheyLeave_ThenTheSellerIsAsIfItDidNotExist()
    {
        // Given
        await MemberAsync(MemberRole.Owner, _owner);

        // When
        var result = await Leave().HandleAsync(new LeaveSellerCommand
        {
            SellerId = _seller.PublicId,
            ActingIdentityId = Guid.NewGuid()
        }, Token);

        // Then
        Assert.Equal([SellerAccessMessages.NotFound], result.Errors);
        NothingChanged();
    }
}
