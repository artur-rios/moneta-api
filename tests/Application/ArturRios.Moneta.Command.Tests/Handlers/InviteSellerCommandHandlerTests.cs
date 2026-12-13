using System.Security.Cryptography;
using System.Text;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class InviteSellerCommandHandlerTests
{
    private static readonly Guid s_admin = Guid.NewGuid();

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 13, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<SellerInvitation, long> _invitations = new();
    private readonly Mock<IHeimdallClient> _heimdall = new();
    private readonly Mock<IEmailOutbox> _outbox = new();
    private readonly Mock<IUiLinks> _links = new();
    private readonly List<EmailMessage> _queued = [];

    public InviteSellerCommandHandlerTests()
    {
        HeimdallAnswers(RegistrationInvitationOutcome.Sent);
        _links.Setup(links => links.Invitation(It.IsAny<string>()))
            .Returns((string token) => new Uri($"https://moneta.test/invitations/{token}"));
        _outbox.Setup(outbox => outbox.Queue(It.IsAny<EmailMessage>())).Returns((EmailMessage message) =>
        {
            _queued.Add(message);
            return OutgoingEmail.Create(message.To, message.ReplyTo, "v1:sealed", _clock.GetUtcNow());
        });
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private InviteSellerCommandHandler Handler() => new(_invitations, _heimdall.Object, _outbox.Object, _links.Object,
        new InviteSellerCommandValidator(), _clock);

    private void HeimdallAnswers(RegistrationInvitationOutcome outcome) =>
        _heimdall.Setup(heimdall => heimdall.SendRegistrationInvitationAsync(It.IsAny<string>(), It.IsAny<TimeSpan>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(outcome);

    private static InviteSellerCommand Command(string email) => new() { Email = email, ActingIdentityId = s_admin };

    private async Task<SellerInvitation> StoredAsync(string email, DateTimeOffset createdAt)
    {
        var invitation = SellerInvitation.Create(email, RandomNumberGenerator.GetBytes(32),
            HeimdallInvitationResult.Sent, s_admin, createdAt);
        await _invitations.CreateAsync(invitation, Token);

        return invitation;
    }

    [UnitFact]
    public async Task GivenAnAddress_WhenInvited_ThenTheInvitationIsRecordedOpenAndItsEmailQueuedAndTried()
    {
        // When
        var result = await Handler().HandleAsync(Command("  Ada@Example.com "), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([SellerInvitationMessages.Created], result.Messages);
        var invitation = Assert.Single(_invitations.Query());
        Assert.Equal("ada@example.com", invitation.Email);
        Assert.Equal(InvitationState.Open, invitation.State);
        Assert.Equal(s_admin, invitation.InvitedBy);
        Assert.Equal(_clock.GetUtcNow().AddDays(7), invitation.ExpiresAt);
        Assert.Equal(HeimdallInvitationResult.Sent, invitation.HeimdallResult);
        Assert.NotNull(invitation.OutgoingEmail);

        _heimdall.Verify(heimdall => heimdall.SendRegistrationInvitationAsync("ada@example.com", TimeSpan.FromDays(7),
            It.IsAny<CancellationToken>()), Times.Once);
        _outbox.Verify(outbox => outbox.TrySendAsync(invitation.OutgoingEmail!, It.IsAny<CancellationToken>()),
            Times.Once);

        var data = result.Data!;
        Assert.Equal(invitation.PublicId, data.Id);
        Assert.Equal("ada@example.com", data.Email);
        Assert.Equal(InvitationState.Open, data.State);
        Assert.Equal(invitation.ExpiresAt, data.ExpiresAt);
        Assert.Equal(OutgoingEmailState.Pending, data.EmailState);
    }

    [UnitFact]
    public async Task GivenAnInvitation_WhenItsEmailIsComposed_ThenItLinksToTheTokenWhoseHashIsStored()
    {
        // When
        await Handler().HandleAsync(Command("ada@example.com"), Token);

        // Then
        var message = Assert.Single(_queued);
        Assert.Equal("ada@example.com", message.To);
        var token = message.Body.Split("https://moneta.test/invitations/")[1].Split(['\n', ' ', '\r'])[0];
        Assert.Equal(43, token.Length);
        Assert.Equal(SHA256.HashData(Encoding.ASCII.GetBytes(token)), Assert.Single(_invitations.Query()).TokenHash);
        Assert.Contains("Moneta", message.Subject);
        Assert.Contains("registr", message.Body);
    }

    [UnitFact]
    public async Task GivenTwoInvitations_WhenSent_ThenEachHasItsOwnToken()
    {
        // When
        await Handler().HandleAsync(Command("ada@example.com"), Token);
        await Handler().HandleAsync(Command("bob@example.com"), Token);

        // Then
        var hashes = _invitations.Query().Select(invitation => Convert.ToHexString(invitation.TokenHash)).ToList();
        Assert.Equal(2, hashes.Distinct().Count());
    }

    [UnitTheory]
    [InlineData("", SellerInvitationMessages.EmailRequired)]
    [InlineData("   ", SellerInvitationMessages.EmailRequired)]
    [InlineData("not-an-address", SellerInvitationMessages.EmailInvalid)]
    [InlineData("ada@", SellerInvitationMessages.EmailInvalid)]
    [InlineData("Ada <ada@example.com>", SellerInvitationMessages.EmailInvalid)]
    public async Task GivenABadAddress_WhenInvited_ThenItIsRefusedAndNothingIsRecorded(string email, string message)
    {
        // When
        var result = await Handler().HandleAsync(Command(email), Token);

        // Then
        Assert.False(result.Success);
        Assert.Equal([message], result.Errors);
        Assert.Empty(_invitations.Query());
        _heimdall.VerifyNoOtherCalls();
    }

    [UnitFact]
    public async Task GivenAnAddressTooLong_WhenInvited_ThenItIsInvalid()
    {
        // When
        var result = await Handler().HandleAsync(Command(new string('a', 250) + "@example.com"), Token);

        // Then
        Assert.Equal([SellerInvitationMessages.EmailInvalid], result.Errors);
    }

    [UnitFact]
    public async Task GivenAnOpenInvitationForTheAddress_WhenInvitedAgain_ThenItIsAConflictAndHeimdallIsNotAsked()
    {
        // Given
        await StoredAsync("ada@example.com", _clock.GetUtcNow().AddDays(-1));

        // When
        var result = await Handler().HandleAsync(Command("ADA@example.com"), Token);

        // Then
        Assert.Equal([SellerInvitationMessages.OpenInvitationExists], result.Errors);
        Assert.Single(_invitations.Query());
        _heimdall.VerifyNoOtherCalls();
    }

    [UnitFact]
    public async Task GivenAnExpiredInvitationForTheAddress_WhenInvitedAgain_ThenTheOldOneIsMarkedExpiredAndANewOneOpened()
    {
        // Given
        var old = await StoredAsync("ada@example.com", _clock.GetUtcNow().AddDays(-8));

        // When
        var result = await Handler().HandleAsync(Command("ada@example.com"), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal(InvitationState.Expired, old.State);
        Assert.Equal(2, _invitations.Query().Count());
    }

    [UnitFact]
    public async Task GivenARevokedInvitationForTheAddress_WhenInvitedAgain_ThenANewOneIsOpened()
    {
        // Given
        var old = await StoredAsync("ada@example.com", _clock.GetUtcNow().AddDays(-1));
        old.Revoke(_clock.GetUtcNow());

        // When
        var result = await Handler().HandleAsync(Command("ada@example.com"), Token);

        // Then
        Assert.True(result.Success);
    }

    [UnitFact]
    public async Task GivenAnAddressAlreadyRegistered_WhenInvited_ThenItIsRecordedAndTheEmailSaysToSignIn()
    {
        // Given
        HeimdallAnswers(RegistrationInvitationOutcome.AlreadyRegistered);

        // When
        var result = await Handler().HandleAsync(Command("ada@example.com"), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal(HeimdallInvitationResult.AlreadyRegistered, Assert.Single(_invitations.Query()).HeimdallResult);
        Assert.Equal(HeimdallInvitationResult.AlreadyRegistered, result.Data!.HeimdallResult);
        var body = Assert.Single(_queued).Body;
        Assert.Contains("sign in", body);
        Assert.DoesNotContain("registration invitation", body);
    }

    [UnitTheory]
    [InlineData(RegistrationInvitationOutcome.Unavailable, SellerInvitationMessages.HeimdallUnavailable)]
    [InlineData(RegistrationInvitationOutcome.Refused, SellerInvitationMessages.HeimdallRefused)]
    [InlineData(RegistrationInvitationOutcome.InvalidAddress, SellerInvitationMessages.EmailInvalid)]
    public async Task GivenHeimdallNotSending_WhenInvited_ThenNothingIsRecordedOrEmailed(
        RegistrationInvitationOutcome outcome, string message)
    {
        // Given
        HeimdallAnswers(outcome);

        // When
        var result = await Handler().HandleAsync(Command("ada@example.com"), Token);

        // Then
        Assert.Equal([message], result.Errors);
        Assert.Empty(_invitations.Query());
        _outbox.VerifyNoOtherCalls();
    }
}
