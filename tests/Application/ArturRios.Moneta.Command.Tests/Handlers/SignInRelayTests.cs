using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Outbound;
using ArturRios.Util.Test.Attributes;
using ArturRios.Util.Test.Mock;
using Moq;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class SignInRelayTests
{
    private static readonly DateTimeOffset s_expiry = new(2026, 12, 13, 13, 0, 0, TimeSpan.Zero);
    private static readonly Guid s_identity = Guid.NewGuid();

    private readonly Mock<IHeimdallClient> _heimdall = new();
    private readonly Mock<IHeimdallTokenReader> _reader = new();
    private readonly AsyncFakeRepository<Member, long> _members = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ServiceResult<HeimdallAnswer<HeimdallSignIn>> Signed(string token = "person-token",
        bool processingRestricted = false) =>
        ServiceResult<HeimdallAnswer<HeimdallSignIn>>.Answer(200,
            new HeimdallAnswer<HeimdallSignIn>(new HeimdallSignIn(token, s_expiry, false, null, null, processingRestricted),
                ["Login successful."], []));

    private static ServiceResult<HeimdallAnswer<HeimdallSignIn>> Challenged() =>
        ServiceResult<HeimdallAnswer<HeimdallSignIn>>.Answer(200,
            new HeimdallAnswer<HeimdallSignIn>(new HeimdallSignIn(null, null, true, "challenge", ["Totp", "Email"], false),
                ["Two-factor authentication required."], []));

    private static ServiceResult<HeimdallAnswer<HeimdallSignIn>> Status(int status) =>
        ServiceResult<HeimdallAnswer<HeimdallSignIn>>.Answer(status, new HeimdallAnswer<HeimdallSignIn>(null, [], ["No."]));

    private static ServiceResult<HeimdallAnswer<HeimdallSignIn>> Down() =>
        ServiceResult<HeimdallAnswer<HeimdallSignIn>>.Failed(ServiceFailure.Unavailable);

    private void SignInAnswers(bool inScope, ServiceResult<HeimdallAnswer<HeimdallSignIn>> result) =>
        _heimdall.Setup(heimdall => heimdall.SignInAsync("ada@example.com", "secret", inScope,
            It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private void TokenReadsAs(HeimdallTokenReading reading) =>
        _reader.Setup(reader => reader.ReadAsync("person-token", It.IsAny<CancellationToken>())).ReturnsAsync(reading);

    private MemberProfiles Profiles() => new(_members, _heimdall.Object);

    private SignInCommandHandler SignIn() =>
        new(_heimdall.Object, _reader.Object, Profiles(), new SignInCommandValidator());

    private static SignInCommand Credentials() => new() { Email = "ada@example.com", Password = "secret" };

    [UnitFact]
    public async Task GivenAMembersCredentials_WhenSignedIn_ThenHeimdallsTokenIsReturnedAsAMembers()
    {
        // Given
        SignInAnswers(true, Signed());
        TokenReadsAs(HeimdallTokenReading.Trusted(new HeimdallIdentity(s_identity, HeimdallRole.Member)));

        // When
        var result = await SignIn().HandleAsync(Credentials(), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([AuthMessages.SignedIn], result.Messages);
        Assert.Equal("person-token", result.Data!.Token);
        Assert.Equal(s_expiry, result.Data.ExpiresAt);
        Assert.Equal(SignedInRole.Member, result.Data.Role);
        Assert.False(result.Data.RequiresTwoFactor);
        _heimdall.Verify(heimdall => heimdall.SignInAsync(It.IsAny<string>(), It.IsAny<string>(), false,
            It.IsAny<CancellationToken>()), Times.Never);
    }

    [UnitFact]
    public async Task GivenAMemberOfASeller_WhenSignedIn_ThenTheirMembershipTakesHeimdallsNameAndEmail()
    {
        // Given
        var member = Member.Create(Seller.Create("Shop", "BR", s_expiry), s_identity, "Ada", "ada@example.com",
            MemberRole.Owner, s_expiry);
        await _members.CreateAsync(member, Token);
        SignInAnswers(true, Signed());
        TokenReadsAs(HeimdallTokenReading.Trusted(new HeimdallIdentity(s_identity, HeimdallRole.Member)));
        _heimdall.Setup(heimdall => heimdall.GetPersonAsync(s_identity, "person-token", It.IsAny<CancellationToken>()))
            .ReturnsAsync(ServiceResult<HeimdallAnswer<HeimdallPerson>>.Answer(200,
                new HeimdallAnswer<HeimdallPerson>(new HeimdallPerson(s_identity, "Ada L.", "ada.l@example.com"), [], [])));

        // When
        var result = await SignIn().HandleAsync(Credentials(), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal("Ada L.", member.Name);
        Assert.Equal("ada.l@example.com", member.Email);
    }

    [UnitFact]
    public async Task GivenThePlatformAdminsCredentials_WhenSignedIn_ThenTheAdminSignInIsTriedAndReturnedAsThePlatformAdmins()
    {
        // Given
        SignInAnswers(true, Status(401));
        SignInAnswers(false, Signed());
        TokenReadsAs(HeimdallTokenReading.Trusted(new HeimdallIdentity(s_identity, HeimdallRole.ScopeAdmin)));

        // When
        var result = await SignIn().HandleAsync(Credentials(), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal(SignedInRole.PlatformAdmin, result.Data!.Role);
    }

    [UnitFact]
    public async Task GivenWrongCredentials_WhenSignedIn_ThenTheyAreInvalid()
    {
        // Given
        SignInAnswers(true, Status(401));
        SignInAnswers(false, Status(401));

        // When
        var result = await SignIn().HandleAsync(Credentials(), Token);

        // Then
        Assert.Equal([AuthMessages.InvalidCredentials], result.Errors);
        Assert.Null(result.Data);
    }

    [UnitTheory]
    [InlineData(HeimdallTokenTrust.OutsideScope)]
    [InlineData(HeimdallTokenTrust.Untrusted)]
    public async Task GivenAnAdminOfAnotherScope_WhenSignedIn_ThenTheyHaveNoAccess(HeimdallTokenTrust trust)
    {
        // Given
        SignInAnswers(true, Status(401));
        SignInAnswers(false, Signed());
        TokenReadsAs(new HeimdallTokenReading(trust, null));

        // When
        var result = await SignIn().HandleAsync(Credentials(), Token);

        // Then
        Assert.Equal([AuthMessages.NoAccess], result.Errors);
        Assert.Null(result.Data);
    }

    [UnitFact]
    public async Task GivenAnAccountWithTwoFactor_WhenSignedIn_ThenTheChallengeIsReturned()
    {
        // Given
        SignInAnswers(true, Challenged());

        // When
        var result = await SignIn().HandleAsync(Credentials(), Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([AuthMessages.TwoFactorRequired], result.Messages);
        Assert.True(result.Data!.RequiresTwoFactor);
        Assert.Equal("challenge", result.Data.ChallengeToken);
        Assert.Equal(["Totp", "Email"], result.Data.AvailableMethods!);
        Assert.Null(result.Data.Token);
        _reader.VerifyNoOtherCalls();
    }

    [UnitFact]
    public async Task GivenAnAccountWhoseProcessingIsRestricted_WhenSignedIn_ThenItIsRefused()
    {
        // Given
        SignInAnswers(true, Signed(processingRestricted: true));

        // When
        var result = await SignIn().HandleAsync(Credentials(), Token);

        // Then
        Assert.Equal([AuthMessages.ProcessingRestricted], result.Errors);
    }

    [UnitTheory]
    [InlineData(400, AuthMessages.InvalidRequest)]
    [InlineData(402, AuthMessages.SignInUnavailable)]
    [InlineData(429, AuthMessages.TooManyAttempts)]
    [InlineData(404, AuthMessages.SignInUnavailable)]
    public async Task GivenHeimdallsRefusal_WhenSignedIn_ThenItIsTranslated(int status, string message)
    {
        // Given
        SignInAnswers(true, Status(status));

        // When
        var result = await SignIn().HandleAsync(Credentials(), Token);

        // Then
        Assert.Equal([message], result.Errors);
    }

    [UnitFact]
    public async Task GivenHeimdallUnavailable_WhenSignedIn_ThenSignInIsUnavailable()
    {
        // Given
        SignInAnswers(true, Down());

        // When
        var result = await SignIn().HandleAsync(Credentials(), Token);

        // Then
        Assert.Equal([AuthMessages.SignInUnavailable], result.Errors);
    }

    [UnitFact]
    public async Task GivenHeimdallUnavailableForTheAdminSignIn_WhenSignedIn_ThenSignInIsUnavailable()
    {
        // Given
        SignInAnswers(true, Status(401));
        SignInAnswers(false, Down());

        // When
        var result = await SignIn().HandleAsync(Credentials(), Token);

        // Then
        Assert.Equal([AuthMessages.SignInUnavailable], result.Errors);
    }

    [UnitFact]
    public async Task GivenNoEmailOrPassword_WhenSignedIn_ThenBothAreRequiredAndHeimdallIsNotCalled()
    {
        // When
        var result = await SignIn().HandleAsync(new SignInCommand { Email = " ", Password = "" }, Token);

        // Then
        Assert.Equal([AuthMessages.EmailRequired, AuthMessages.PasswordRequired], result.Errors);
        _heimdall.VerifyNoOtherCalls();
    }

    [UnitFact]
    public async Task GivenAValidCode_WhenTheChallengeIsVerified_ThenTheTokenIsReturned()
    {
        // Given
        _heimdall.Setup(heimdall => heimdall.VerifyTwoFactorAsync("challenge", "123456", null,
            It.IsAny<CancellationToken>())).ReturnsAsync(Signed());
        TokenReadsAs(HeimdallTokenReading.Trusted(new HeimdallIdentity(s_identity, HeimdallRole.ScopeAdmin)));

        // When
        var result = await new VerifyTwoFactorCommandHandler(_heimdall.Object, _reader.Object, Profiles(),
                new VerifyTwoFactorCommandValidator())
            .HandleAsync(new VerifyTwoFactorCommand { ChallengeToken = "challenge", Code = "123456" }, Token);

        // Then
        Assert.Equal([AuthMessages.SignedIn], result.Messages);
        Assert.Equal(SignedInRole.PlatformAdmin, result.Data!.Role);
    }

    [UnitTheory]
    [InlineData(401, AuthMessages.TwoFactorRejected)]
    [InlineData(429, AuthMessages.TooManyAttempts)]
    public async Task GivenARejectedCode_WhenTheChallengeIsVerified_ThenItIsTranslated(int status, string message)
    {
        // Given
        _heimdall.Setup(heimdall => heimdall.VerifyTwoFactorAsync(It.IsAny<string>(), It.IsAny<string?>(),
            It.IsAny<string?>(), It.IsAny<CancellationToken>())).ReturnsAsync(Status(status));

        // When
        var result = await new VerifyTwoFactorCommandHandler(_heimdall.Object, _reader.Object, Profiles(),
                new VerifyTwoFactorCommandValidator())
            .HandleAsync(new VerifyTwoFactorCommand { ChallengeToken = "challenge", RecoveryCode = "abcd-efgh" }, Token);

        // Then
        Assert.Equal([message], result.Errors);
    }

    [UnitFact]
    public async Task GivenNoChallengeOrCode_WhenVerified_ThenBothAreRequired()
    {
        // When
        var result = await new VerifyTwoFactorCommandHandler(_heimdall.Object, _reader.Object, Profiles(),
            new VerifyTwoFactorCommandValidator()).HandleAsync(new VerifyTwoFactorCommand(), Token);

        // Then
        Assert.Equal([AuthMessages.ChallengeRequired, AuthMessages.CodeRequired], result.Errors);
        _heimdall.VerifyNoOtherCalls();
    }

    [UnitTheory]
    [InlineData(200, null)]
    [InlineData(400, AuthMessages.TwoFactorRejected)]
    [InlineData(401, AuthMessages.TwoFactorRejected)]
    [InlineData(429, AuthMessages.TooManyAttempts)]
    [InlineData(0, AuthMessages.SignInUnavailable)]
    public async Task GivenAChallenge_WhenItsCodeIsResent_ThenHeimdallsAnswerIsTranslated(int status, string? error)
    {
        // Given
        _heimdall.Setup(heimdall => heimdall.ResendTwoFactorCodeAsync("challenge", It.IsAny<CancellationToken>()))
            .ReturnsAsync(status == 0
                ? ServiceResult<HeimdallAnswer<object>>.Failed(ServiceFailure.Unavailable)
                : ServiceResult<HeimdallAnswer<object>>.Answer(status, null));

        // When
        var result = await new ResendTwoFactorCodeCommandHandler(_heimdall.Object, new ResendTwoFactorCodeCommandValidator())
            .HandleAsync(new ResendTwoFactorCodeCommand { ChallengeToken = "challenge" }, Token);

        // Then
        if (error is null)
        {
            Assert.Equal([AuthMessages.CodeResent], result.Messages);
        }
        else
        {
            Assert.Equal([error], result.Errors);
        }
    }

    [UnitFact]
    public async Task GivenNoChallenge_WhenItsCodeIsResent_ThenItIsRequired()
    {
        // When
        var result = await new ResendTwoFactorCodeCommandHandler(_heimdall.Object, new ResendTwoFactorCodeCommandValidator())
            .HandleAsync(new ResendTwoFactorCodeCommand(), Token);

        // Then
        Assert.Equal([AuthMessages.ChallengeRequired], result.Errors);
    }

    [UnitFact]
    public async Task GivenAGoogleIdToken_WhenSignedIn_ThenTheTokenIsReturned()
    {
        // Given
        _heimdall.Setup(heimdall => heimdall.SignInWithGoogleAsync("id-token", "nonce", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Signed());
        TokenReadsAs(HeimdallTokenReading.Trusted(new HeimdallIdentity(s_identity, HeimdallRole.Member)));

        // When
        var result = await new GoogleSignInCommandHandler(_heimdall.Object, _reader.Object, Profiles(),
                new GoogleSignInCommandValidator())
            .HandleAsync(new GoogleSignInCommand { IdToken = "id-token", Nonce = "nonce" }, Token);

        // Then
        Assert.Equal("person-token", result.Data!.Token);
    }

    [UnitTheory]
    [InlineData(401, AuthMessages.GoogleRejected)]
    [InlineData(403, AuthMessages.GoogleNotAvailable)]
    [InlineData(409, AuthMessages.AccountExists)]
    public async Task GivenHeimdallRefusingGoogle_WhenSignedIn_ThenItIsTranslated(int status, string message)
    {
        // Given
        _heimdall.Setup(heimdall => heimdall.SignInWithGoogleAsync(It.IsAny<string>(), It.IsAny<string?>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(Status(status));

        // When
        var result = await new GoogleSignInCommandHandler(_heimdall.Object, _reader.Object, Profiles(),
                new GoogleSignInCommandValidator())
            .HandleAsync(new GoogleSignInCommand { IdToken = "id-token" }, Token);

        // Then
        Assert.Equal([message], result.Errors);
    }

    [UnitFact]
    public async Task GivenNoGoogleIdToken_WhenSignedIn_ThenItIsRequired()
    {
        // When
        var result = await new GoogleSignInCommandHandler(_heimdall.Object, _reader.Object, Profiles(),
            new GoogleSignInCommandValidator()).HandleAsync(new GoogleSignInCommand(), Token);

        // Then
        Assert.Equal([AuthMessages.IdTokenRequired], result.Errors);
    }
}
