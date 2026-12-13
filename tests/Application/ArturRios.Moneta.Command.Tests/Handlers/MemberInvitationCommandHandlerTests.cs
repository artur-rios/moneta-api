using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class MemberInvitationCommandHandlerTests
{
    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<MemberInvitation, long> _invitations = new();
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly Mock<IHeimdallClient> _heimdall = new();
    private readonly Mock<IEmailOutbox> _outbox = new();
    private readonly Mock<IUiLinks> _links = new();
    private readonly List<EmailMessage> _queued = [];
    private readonly Guid _owner = Guid.NewGuid();
    private readonly Seller _seller;

    public MemberInvitationCommandHandlerTests()
    {
        HeimdallAnswers(RegistrationInvitationOutcome.Sent);
        _links.Setup(links => links.Invitation(It.IsAny<string>()))
            .Returns((string token) => new Uri($"https://moneta.test/invitations/{token}"));
        _outbox.Setup(outbox => outbox.Queue(It.IsAny<EmailMessage>())).Returns((EmailMessage message) =>
        {
            _queued.Add(message);
            return OutgoingEmail.Create(message.To, message.ReplyTo, "v1:sealed", _clock.GetUtcNow());
        });
        _seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        _members.CreateAsync(Member.Create(_seller, _owner, "Olga", "olga@example.com", MemberRole.Owner,
            _clock.GetUtcNow()), TestContext.Current.CancellationToken).GetAwaiter().GetResult();
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private InviteMemberCommandHandler Invite() => new(_invitations, _members, new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()),
        _heimdall.Object, _outbox.Object, _links.Object, new InviteMemberCommandValidator(), _clock);

    private RevokeMemberInvitationCommandHandler Revoke() => new(_invitations, new SellerAccess(_members, new AsyncFakeRepository<FormerMember, long>()), _clock);

    private void HeimdallAnswers(RegistrationInvitationOutcome outcome) =>
        _heimdall.Setup(heimdall => heimdall.SendRegistrationInvitationAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(outcome);

    private InviteMemberCommand Command(string email, string? role = "Admin", Guid? caller = null) => new()
    {
        Email = email,
        Role = role,
        SellerId = _seller.PublicId,
        ActingIdentityId = caller ?? _owner
    };

    private async Task<Guid> MemberAsync(MemberRole role, string email = "mia@example.com")
    {
        var identity = Guid.NewGuid();
        await _members.CreateAsync(Member.Create(_seller, identity, null, email, role, _clock.GetUtcNow()), Token);

        return identity;
    }

    private async Task<MemberInvitation> StoredAsync(string email, DateTimeOffset createdAt, Seller? seller = null)
    {
        var invitation = MemberInvitation.Create(seller ?? _seller, email, MemberRole.Viewer,
            InvitationTokens.Hash(InvitationTokens.New()), HeimdallInvitationResult.Sent, _owner, createdAt);
        await _invitations.CreateAsync(invitation, Token);

        return invitation;
    }

    [UnitFact]
    public async Task GivenAnOwner_WhenTheyInviteAnAddressInARole_ThenTheInvitationIsOpenAndItsEmailQueuedAndTried()
    {
        // When
        var result = await Invite().HandleAsync(Command("  Ada@Example.com ", "viewer"), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([MemberInvitationMessages.Created], result.Messages);
        var invitation = Assert.Single(_invitations.Query());
        Assert.Equal("ada@example.com", invitation.Email);
        Assert.Equal(MemberRole.Viewer, invitation.Role);
        Assert.Same(_seller, invitation.Seller);
        Assert.Equal(_owner, invitation.InvitedBy);
        Assert.Equal(_clock.GetUtcNow().AddDays(7), invitation.ExpiresAt);
        Assert.Equal(invitation.PublicId, result.Data!.Id);
        Assert.Equal(MemberRole.Viewer, result.Data.Role);
        _heimdall.Verify(heimdall => heimdall.SendRegistrationInvitationAsync("ada@example.com", TimeSpan.FromDays(7),
            It.IsAny<CancellationToken>()));
        var email = Assert.Single(_queued);
        Assert.Equal("ada@example.com", email.To);
        Assert.Contains("Alpha", email.Body);
        _outbox.Verify(outbox => outbox.TrySendAsync(invitation.OutgoingEmail!, It.IsAny<CancellationToken>()));
    }

    [UnitFact]
    public async Task GivenAnInvitation_WhenItsEmailIsComposed_ThenItLinksToTheTokenWhoseHashIsStored()
    {
        // When
        await Invite().HandleAsync(Command("ada@example.com"), Token);

        // Then
        var link = Assert.Single(_queued).Body.Split(["https://moneta.test/invitations/"], StringSplitOptions.None)[1]
            .Split(['\n', '\r', ' '])[0];
        Assert.True(InvitationTokens.Hash(link).SequenceEqual(Assert.Single(_invitations.Query()).TokenHash));
    }

    [UnitTheory]
    [InlineData(MemberRole.Admin)]
    [InlineData(MemberRole.Viewer)]
    public async Task GivenAnAdminOrViewer_WhenTheyInvite_ThenTheirRoleForbidsItAndHeimdallIsNotAsked(MemberRole role)
    {
        // Given
        var caller = await MemberAsync(role);

        // When
        var result = await Invite().HandleAsync(Command("ada@example.com", caller: caller), Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], result.Errors);
        Assert.Empty(_invitations.Query());
        _heimdall.VerifyNoOtherCalls();
    }

    [UnitFact]
    public async Task GivenSomeoneWhoIsNotAMember_WhenTheyInvite_ThenTheSellerIsAsIfItDidNotExist()
    {
        // When
        var result = await Invite().HandleAsync(Command("ada@example.com", caller: Guid.NewGuid()), Token);

        // Then
        Assert.Equal([SellerAccessMessages.NotFound], result.Errors);
    }

    [UnitFact]
    public async Task GivenASuspendedSeller_WhenItsOwnerInvites_ThenItIsReadOnly()
    {
        // Given
        _seller.State = SellerState.Suspended;

        // When
        var result = await Invite().HandleAsync(Command("ada@example.com"), Token);

        // Then
        Assert.Equal([SellerAccessMessages.Suspended], result.Errors);
        Assert.Empty(_invitations.Query());
    }

    [UnitTheory]
    [InlineData("", "Admin", MemberInvitationMessages.EmailRequired)]
    [InlineData("not-an-address", "Admin", MemberInvitationMessages.EmailInvalid)]
    [InlineData("ada@example.com", null, MemberInvitationMessages.RoleRequired)]
    [InlineData("ada@example.com", "Boss", MemberInvitationMessages.RoleInvalid)]
    [InlineData("ada@example.com", "1", MemberInvitationMessages.RoleInvalid)]
    public async Task GivenABadField_WhenInvited_ThenItIsRefusedAndNothingIsRecorded(string email, string? role,
        string message)
    {
        // When
        var result = await Invite().HandleAsync(Command(email, role), Token);

        // Then
        Assert.Equal([message], result.Errors);
        Assert.Empty(_invitations.Query());
        _heimdall.VerifyNoOtherCalls();
    }

    [UnitFact]
    public async Task GivenAnAddressAlreadyAMember_WhenInvited_ThenItSaysSo()
    {
        // Given
        await MemberAsync(MemberRole.Viewer, "mia@example.com");

        // When
        var result = await Invite().HandleAsync(Command("MIA@example.com"), Token);

        // Then
        Assert.Equal([MemberInvitationMessages.AlreadyMember], result.Errors);
        _heimdall.VerifyNoOtherCalls();
    }

    [UnitFact]
    public async Task GivenAnOpenInvitationForTheAddress_WhenInvitedAgain_ThenItSaysSo()
    {
        // Given
        await StoredAsync("ada@example.com", _clock.GetUtcNow().AddDays(-1));

        // When
        var result = await Invite().HandleAsync(Command("ada@example.com"), Token);

        // Then
        Assert.Equal([MemberInvitationMessages.OpenInvitationExists], result.Errors);
        Assert.Single(_invitations.Query());
    }

    [UnitFact]
    public async Task GivenAnOpenInvitationToAnotherSeller_WhenInvited_ThenItIsNoObstacle()
    {
        // Given
        var other = Seller.Create("Zeta", "BR", _clock.GetUtcNow());
        await StoredAsync("ada@example.com", _clock.GetUtcNow().AddDays(-1), other);

        // When
        var result = await Invite().HandleAsync(Command("ada@example.com"), Token);

        // Then
        Assert.True(result.Success);
    }

    [UnitFact]
    public async Task GivenAnExpiredInvitationForTheAddress_WhenInvitedAgain_ThenTheOldOneIsWrittenExpiredAndANewOneOpened()
    {
        // Given
        var old = await StoredAsync("ada@example.com", _clock.GetUtcNow().AddDays(-8));

        // When
        var result = await Invite().HandleAsync(Command("ada@example.com"), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal(InvitationState.Expired, old.State);
        Assert.Equal(2, _invitations.Query().Count());
    }

    [UnitFact]
    public async Task GivenAnAddressAlreadyRegistered_WhenInvited_ThenItIsRecordedAndTheEmailSaysToSignIn()
    {
        // Given
        HeimdallAnswers(RegistrationInvitationOutcome.AlreadyRegistered);

        // When
        var result = await Invite().HandleAsync(Command("ada@example.com"), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal(HeimdallInvitationResult.AlreadyRegistered, result.Data!.HeimdallResult);
        Assert.Contains("You already have an account", Assert.Single(_queued).Body);
    }

    [UnitTheory]
    [InlineData(RegistrationInvitationOutcome.Unavailable, MemberInvitationMessages.HeimdallUnavailable)]
    [InlineData(RegistrationInvitationOutcome.Refused, MemberInvitationMessages.HeimdallRefused)]
    [InlineData(RegistrationInvitationOutcome.InvalidAddress, MemberInvitationMessages.EmailInvalid)]
    public async Task GivenHeimdallNotSending_WhenInvited_ThenNothingIsRecordedOrEmailed(
        RegistrationInvitationOutcome outcome, string message)
    {
        // Given
        HeimdallAnswers(outcome);

        // When
        var result = await Invite().HandleAsync(Command("ada@example.com"), Token);

        // Then
        Assert.Equal([message], result.Errors);
        Assert.Empty(_invitations.Query());
        Assert.Empty(_queued);
    }

    [UnitFact]
    public async Task GivenAnOpenInvitation_WhenTheOwnerRevokesIt_ThenItIsRevoked()
    {
        // Given
        var invitation = await StoredAsync("ada@example.com", _clock.GetUtcNow().AddDays(-1));

        // When
        var result = await Revoke().HandleAsync(new RevokeMemberInvitationCommand
        {
            SellerId = _seller.PublicId,
            InvitationId = invitation.PublicId,
            ActingIdentityId = _owner
        }, Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([MemberInvitationMessages.Revoked], result.Messages);
        Assert.Equal(InvitationState.Revoked, invitation.State);
    }

    [UnitTheory]
    [InlineData(1, MemberInvitationMessages.AlreadyAccepted)]
    [InlineData(2, MemberInvitationMessages.AlreadyRevoked)]
    [InlineData(3, MemberInvitationMessages.AlreadyExpired)]
    public async Task GivenAnInvitationNoLongerOpen_WhenRevoked_ThenItSaysWhichAndNothingChanges(int which,
        string message)
    {
        // Given
        var invitation = await StoredAsync("ada@example.com",
            _clock.GetUtcNow().AddDays(which == 3 ? -8 : -1));
        if (which == 1)
        {
            invitation.Accept(_clock.GetUtcNow());
        }
        else if (which == 2)
        {
            invitation.Revoke(_clock.GetUtcNow());
        }

        var before = invitation.State;

        // When
        var result = await Revoke().HandleAsync(new RevokeMemberInvitationCommand
        {
            SellerId = _seller.PublicId,
            InvitationId = invitation.PublicId,
            ActingIdentityId = _owner
        }, Token);

        // Then
        Assert.Equal([message], result.Errors);
        Assert.Equal(before, invitation.State);
    }

    [UnitFact]
    public async Task GivenAnotherSellersInvitation_WhenRevoked_ThenItIsNotFound()
    {
        // Given
        var other = Seller.Create("Zeta", "BR", _clock.GetUtcNow());
        var invitation = await StoredAsync("ada@example.com", _clock.GetUtcNow().AddDays(-1), other);

        // When
        var result = await Revoke().HandleAsync(new RevokeMemberInvitationCommand
        {
            SellerId = _seller.PublicId,
            InvitationId = invitation.PublicId,
            ActingIdentityId = _owner
        }, Token);

        // Then
        Assert.Equal([MemberInvitationMessages.NotFound], result.Errors);
        Assert.Equal(InvitationState.Open, invitation.State);
    }

    [UnitFact]
    public async Task GivenAnAdmin_WhenTheyRevoke_ThenTheirRoleForbidsIt()
    {
        // Given
        var admin = await MemberAsync(MemberRole.Admin);
        var invitation = await StoredAsync("ada@example.com", _clock.GetUtcNow().AddDays(-1));

        // When
        var result = await Revoke().HandleAsync(new RevokeMemberInvitationCommand
        {
            SellerId = _seller.PublicId,
            InvitationId = invitation.PublicId,
            ActingIdentityId = admin
        }, Token);

        // Then
        Assert.Equal([SellerAccessMessages.RoleForbids], result.Errors);
        Assert.Equal(InvitationState.Open, invitation.State);
    }
}
