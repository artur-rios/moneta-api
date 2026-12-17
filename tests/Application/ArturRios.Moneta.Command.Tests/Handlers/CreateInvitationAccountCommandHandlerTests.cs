using System.Security.Cryptography;
using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Outbound;
using ArturRios.Moneta.Shared.RateLimiting;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Microsoft.Extensions.Time.Testing;
using Moq;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class CreateInvitationAccountCommandHandlerTests
{
    private const string Code = "ABCD-EFGH-JKLM-NPQR";
    private const string Address = "ada@example.com";
    private static readonly Guid s_identity = Guid.NewGuid();

    private readonly FakeTimeProvider _clock = new(new DateTimeOffset(2026, 12, 17, 12, 0, 0, TimeSpan.Zero));
    private readonly AsyncFakeRepository<SellerInvitation, long> _sellerInvitations = new();
    private readonly AsyncFakeRepository<MemberInvitation, long> _memberInvitations = new();
    private readonly AsyncFakeRepository<Member, long> _members = new();
    private readonly Mock<IHeimdallClient> _heimdall = new();
    private readonly Mock<IHeimdallTokenReader> _reader = new();
    private readonly FakeLimiter _limiter = new();

    public CreateInvitationAccountCommandHandlerTests()
    {
        CodeIs(new InvitationCodeResult(InvitationCodeOutcome.Issued, Code));
        RegistrationAnswers(Answer(201, ["Your account is ready. You can sign in now."]));
        _heimdall.Setup(heimdall => heimdall.SignInAsync(Address, "a-long-password", true,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<HeimdallAnswer<HeimdallSignIn>>.Answer(200,
                new HeimdallAnswer<HeimdallSignIn>(
                    new HeimdallSignIn("person-token", _clock.GetUtcNow().AddHours(1), false, null, null, false),
                    ["Login successful."], [])));
        _reader.Setup(reader => reader.ReadAsync("person-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(HeimdallTokenReading.Trusted(new HeimdallIdentity(s_identity, HeimdallRole.Member)));
    }

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private CreateInvitationAccountCommandHandler Handler() => new(_sellerInvitations, _memberInvitations,
        _heimdall.Object, _reader.Object, new MemberProfiles(_members, _heimdall.Object),
        new CreateInvitationAccountCommandValidator(), _limiter, _clock);

    private static ServiceResult<HeimdallAnswer<object>> Answer(int status, string[] messages,
        string[]? errors = null) =>
        ServiceResult<HeimdallAnswer<object>>.Answer(status, new HeimdallAnswer<object>(null, messages, errors ?? []));

    private void CodeIs(InvitationCodeResult result) =>
        _heimdall.Setup(heimdall => heimdall.RequestInvitationCodeAsync(Address, It.IsAny<CancellationToken>()))
            .ReturnsAsync(result);

    private void RegistrationAnswers(ServiceResult<HeimdallAnswer<object>> result) =>
        _heimdall.Setup(heimdall => heimdall.RegisterAsync(Address, "Ada Lovelace", "a-long-password", Code,
            It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private async Task<(string Token, SellerInvitation Invitation)> SellerInvitationAsync(DateTimeOffset? createdAt = null)
    {
        var token = InvitationTokens.New();
        var invitation = SellerInvitation.Create(Address, InvitationTokens.Hash(token),
            HeimdallInvitationResult.NotAsked, Guid.NewGuid(), createdAt ?? _clock.GetUtcNow().AddDays(-1));
        await _sellerInvitations.CreateAsync(invitation, Token);

        return (token, invitation);
    }

    private async Task<string> MemberInvitationAsync()
    {
        var token = InvitationTokens.New();
        var seller = Seller.Create("Alpha", "BR", _clock.GetUtcNow().AddDays(-30));
        await _memberInvitations.CreateAsync(MemberInvitation.Create(seller, Address, MemberRole.Admin,
            InvitationTokens.Hash(token), HeimdallInvitationResult.NotAsked, Guid.NewGuid(),
            _clock.GetUtcNow().AddDays(-1)), Token);

        return token;
    }

    private static CreateInvitationAccountCommand Command(string token) =>
        new() { Token = token, Name = " Ada Lovelace ", Password = "a-long-password" };

    [UnitFact]
    public async Task GivenAnOpenSellerInvitation_WhenCreatingTheAccount_ThenItRegistersWithTheCodeAndSignsIn()
    {
        // Given
        var (token, _) = await SellerInvitationAsync();

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([AuthMessages.SignedIn], result.Messages);
        Assert.Equal("person-token", result.Data!.Token);
        _heimdall.Verify(heimdall => heimdall.RegisterAsync(Address, "Ada Lovelace", "a-long-password", Code,
            It.IsAny<CancellationToken>()), Times.Once);
        _heimdall.Verify(heimdall => heimdall.SignInAsync(Address, "a-long-password", true,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [UnitFact]
    public async Task GivenAnOpenMemberInvitation_WhenCreatingTheAccount_ThenItRegistersWithTheCodeAndSignsIn()
    {
        // Given
        var token = await MemberInvitationAsync();

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal("person-token", result.Data!.Token);
        _heimdall.Verify(heimdall => heimdall.RegisterAsync(Address, "Ada Lovelace", "a-long-password", Code,
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [UnitTheory]
    [InlineData("not-a-token")]
    [InlineData("AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA")]
    public async Task GivenAnUnknownToken_WhenCreatingTheAccount_ThenAnswers404AndHeimdallIsNotCalled(string token)
    {
        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationMessages.NotFound], result.Errors);
        _heimdall.VerifyNoOtherCalls();
    }

    [UnitFact]
    public async Task GivenAnExpiredInvitation_WhenCreatingTheAccount_ThenAnswers409AsAcceptDoes()
    {
        // Given
        var (token, _) = await SellerInvitationAsync(_clock.GetUtcNow().AddDays(-8));

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([SellerInvitationMessages.AlreadyExpired], result.Errors);
        _heimdall.VerifyNoOtherCalls();
    }

    [UnitFact]
    public async Task GivenTheInvitationsAttemptsSpent_WhenCreatingTheAccount_ThenAnswers429AndHeimdallIsNotAsked()
    {
        // Given
        var (token, _) = await SellerInvitationAsync();
        _limiter.Spent = true;

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationAccountMessages.TooManyAttempts], result.Errors);
        _heimdall.VerifyNoOtherCalls();
    }

    [UnitFact]
    public async Task GivenAnAttempt_WhenCreatingTheAccount_ThenItSpendsTheInvitationsBudgetOnlyAfterTheLinkAndFields()
    {
        // Given
        var (token, _) = await SellerInvitationAsync();

        // When
        await Handler().HandleAsync(new CreateInvitationAccountCommand { Token = token, Name = " " }, Token);
        await Handler().HandleAsync(Command("unknown-token"), Token);
        await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([(CreateInvitationAccountCommandHandler.RateLimitScope, token)], _limiter.Acquired);
    }

    [UnitFact]
    public async Task GivenAMissingNameOrPassword_WhenCreatingTheAccount_ThenAnswers400AndHeimdallIsNotCalled()
    {
        // Given
        var (token, _) = await SellerInvitationAsync();

        // When
        var result = await Handler().HandleAsync(new CreateInvitationAccountCommand { Token = token, Name = " " },
            Token);

        // Then
        Assert.Equal([InvitationMessages.NameRequired, AuthMessages.PasswordRequired], result.Errors);
        _heimdall.VerifyNoOtherCalls();
    }

    [UnitFact]
    public async Task GivenHeimdallSaysAlreadyRegistered_WhenCreatingTheAccount_ThenAnswers409SignInInstead()
    {
        // Given
        var (token, _) = await SellerInvitationAsync();
        CodeIs(new InvitationCodeResult(InvitationCodeOutcome.AlreadyRegistered, null));

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationAccountMessages.AlreadyHasAccount], result.Errors);
        _heimdall.Verify(heimdall => heimdall.RegisterAsync(It.IsAny<string>(), It.IsAny<string>(),
            It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [UnitFact]
    public async Task GivenRegistrationAnswers409_WhenCreatingTheAccount_ThenAnswers409SignInInstead()
    {
        // Given
        var (token, _) = await SellerInvitationAsync();
        RegistrationAnswers(Answer(409, [], ["This address already has an account. Sign in instead."]));

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationAccountMessages.AlreadyHasAccount], result.Errors);
        _heimdall.Verify(heimdall => heimdall.SignInAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<bool>(),
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [UnitFact]
    public async Task GivenRegistrationRejectsThePassword_WhenCreatingTheAccount_ThenAnswers400WithHeimdallsFieldErrors()
    {
        // Given
        var (token, _) = await SellerInvitationAsync();
        RegistrationAnswers(Answer(400, [], ["Password must be at least 12 characters long."]));

        // When
        var first = await Handler().HandleAsync(Command(token), Token);
        RegistrationAnswers(Answer(201, ["Your account is ready. You can sign in now."]));
        var second = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal(["Password must be at least 12 characters long."], first.Errors);
        Assert.True(second.Success);
        _heimdall.Verify(heimdall => heimdall.RequestInvitationCodeAsync(Address, It.IsAny<CancellationToken>()),
            Times.Exactly(2));
    }

    [UnitFact]
    public async Task GivenRegistrationSaysTheCodeIsNotValid_WhenCreatingTheAccount_ThenAnswers409AskForANewOne()
    {
        // Given
        var (token, _) = await SellerInvitationAsync();
        RegistrationAnswers(Answer(400, [], ["This invitation code is not valid."]));

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationAccountMessages.CodeNotAccepted], result.Errors);
    }

    [UnitTheory]
    [InlineData(InvitationCodeOutcome.Refused)]
    [InlineData(InvitationCodeOutcome.Unavailable)]
    public async Task GivenHeimdallRefusesMonetasApplication_WhenCreatingTheAccount_ThenAnswers503(
        InvitationCodeOutcome outcome)
    {
        // Given
        var (token, _) = await SellerInvitationAsync();
        CodeIs(new InvitationCodeResult(outcome, null));

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationMessages.HeimdallUnavailable], result.Errors);
    }

    [UnitFact]
    public async Task GivenHeimdallTakesNoAccountForTheAddress_WhenCreatingTheAccount_ThenAnswers400()
    {
        // Given
        var (token, _) = await SellerInvitationAsync();
        CodeIs(new InvitationCodeResult(InvitationCodeOutcome.InvalidAddress, null));

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationAccountMessages.AddressNotAccepted], result.Errors);
    }

    [UnitTheory]
    [InlineData(403)]
    [InlineData(429)]
    [InlineData(500)]
    [InlineData(0)]
    public async Task GivenRegistrationFailingOtherwise_WhenCreatingTheAccount_ThenAnswers503(int status)
    {
        // Given (0: Heimdall unreachable)
        var (token, _) = await SellerInvitationAsync();
        RegistrationAnswers(status == 0
            ? ServiceResult<HeimdallAnswer<object>>.Failed(ServiceFailure.Unavailable)
            : Answer(status, [], ["No."]));

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal([InvitationMessages.HeimdallUnavailable], result.Errors);
    }

    [UnitFact]
    public async Task GivenTheSignInAsksASecondFactor_WhenCreatingTheAccount_ThenTheChallengeIsAnswered()
    {
        // Given
        var (token, _) = await SellerInvitationAsync();
        _heimdall.Setup(heimdall => heimdall.SignInAsync(Address, "a-long-password", true,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<HeimdallAnswer<HeimdallSignIn>>.Answer(200,
                new HeimdallAnswer<HeimdallSignIn>(new HeimdallSignIn(null, null, true, "challenge", ["Email"], false),
                    [], [])));

        // When
        var result = await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([AuthMessages.TwoFactorRequired], result.Messages);
        Assert.True(result.Data!.RequiresTwoFactor);
        Assert.Equal("challenge", result.Data.ChallengeToken);
    }

    [UnitFact]
    public async Task GivenAnAccountCreated_WhenDone_ThenTheInvitationIsStillOpenForAccepting()
    {
        // Given
        var (token, invitation) = await SellerInvitationAsync();

        // When
        await Handler().HandleAsync(Command(token), Token);

        // Then
        Assert.Equal(InvitationState.Open, invitation.StateAt(_clock.GetUtcNow()));
        Assert.Null(invitation.AcceptedAt);
    }

    [UnitFact]
    public void GivenTheCommand_WhenPrinted_ThenThePasswordIsNotShown() =>
        Assert.DoesNotContain("a-long-password", Command(InvitationTokens.New()).ToString());

    private sealed class FakeLimiter : ITargetRateLimiter
    {
        public List<(string Scope, string Target)> Acquired { get; } = [];

        public bool Spent { get; set; }

        public TimeSpan Window => TimeSpan.FromMinutes(5);

        public bool TryAcquire(string scope, string target)
        {
            Acquired.Add((scope, target));

            return !Spent;
        }
    }
}
