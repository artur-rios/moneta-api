using ArturRios.Moneta.Command.Handlers;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Outbound;
using ArturRios.Util.Test.Attributes;
using Moq;

namespace ArturRios.Moneta.Command.Tests.Handlers;

public class PasswordRecoveryHandlersTests
{
    private readonly Mock<IHeimdallClient> _heimdall = new();

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static ServiceResult<HeimdallAnswer<object>> Answer(int status, params string[] errors) =>
        ServiceResult<HeimdallAnswer<object>>.Answer(status, new HeimdallAnswer<object>(null, [], errors));

    private static ServiceResult<HeimdallAnswer<object>> Down() =>
        ServiceResult<HeimdallAnswer<object>>.Failed(ServiceFailure.Unavailable);

    private RequestPasswordRecoveryCommandHandler Recovery() =>
        new(_heimdall.Object, new RequestPasswordRecoveryCommandValidator());

    private ResetPasswordCommandHandler Reset() => new(_heimdall.Object, new ResetPasswordCommandValidator());

    private void RecoveryAnswers(ServiceResult<HeimdallAnswer<object>> result) =>
        _heimdall.Setup(heimdall => heimdall.RequestPasswordRecoveryAsync(It.IsAny<string>(),
            It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private void ResetAnswers(ServiceResult<HeimdallAnswer<object>> result) =>
        _heimdall.Setup(heimdall => heimdall.ResetPasswordAsync("reset-token", "a-new-password",
            It.IsAny<CancellationToken>())).ReturnsAsync(result);

    [UnitTheory]
    [InlineData(200)]
    [InlineData(202)]
    [InlineData(400)]
    [InlineData(404)]
    public async Task GivenAnyAddress_WhenRequestingRecovery_ThenAnswers202WithTheSameMessage(int heimdall)
    {
        // Given (Heimdall answers 200 for every address; 400 for one it cannot read)
        RecoveryAnswers(Answer(heimdall, heimdall >= 400 ? ["No."] : []));

        // When
        var result = await Recovery().HandleAsync(new RequestPasswordRecoveryCommand { Email = " Ada@Example.com " },
            Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([AuthMessages.PasswordRecoveryRequested], result.Messages);
        Assert.Equal("If the address has an account, a link to reset its password is on its way.",
            AuthMessages.PasswordRecoveryRequested);
        _heimdall.Verify(heimdall => heimdall.RequestPasswordRecoveryAsync("Ada@Example.com",
            It.IsAny<CancellationToken>()));
    }

    [UnitTheory]
    [InlineData(0)]
    [InlineData(500)]
    [InlineData(503)]
    public async Task GivenHeimdallUnreachable_WhenRequestingRecovery_ThenAnswers503(int status)
    {
        // Given (0: unreachable)
        RecoveryAnswers(status == 0 ? Down() : Answer(status));

        // When
        var result = await Recovery().HandleAsync(new RequestPasswordRecoveryCommand { Email = "ada@example.com" },
            Token);

        // Then
        Assert.Equal([AuthMessages.PasswordRecoveryUnavailable], result.Errors);
    }

    [UnitFact]
    public async Task GivenHeimdallLimitingTheAddress_WhenRequestingRecovery_ThenAnswers429()
    {
        // Given
        RecoveryAnswers(Answer(429));

        // When
        var result = await Recovery().HandleAsync(new RequestPasswordRecoveryCommand { Email = "ada@example.com" },
            Token);

        // Then
        Assert.Equal([AuthMessages.TooManyAttempts], result.Errors);
    }

    [UnitFact]
    public async Task GivenNoAddress_WhenRequestingRecovery_ThenAnswers400AndHeimdallIsNotCalled()
    {
        // When
        var result = await Recovery().HandleAsync(new RequestPasswordRecoveryCommand { Email = " " }, Token);

        // Then
        Assert.Equal([AuthMessages.EmailRequired], result.Errors);
        _heimdall.VerifyNoOtherCalls();
    }

    [UnitFact]
    public async Task GivenAValidToken_WhenResetting_ThenAnswers200()
    {
        // Given
        ResetAnswers(Answer(200));

        // When
        var result = await Reset().HandleAsync(
            new ResetPasswordCommand { Token = "reset-token", Password = "a-new-password" }, Token);

        // Then
        Assert.True(result.Success);
        Assert.Equal([AuthMessages.PasswordReset], result.Messages);
    }

    [UnitTheory]
    [InlineData("Invalid token.")]
    [InlineData("Token expired.")]
    [InlineData("Token already used.")]
    public async Task GivenAnInvalidOrUsedToken_WhenResetting_ThenAnswers400WithHeimdallsMessage(string message)
    {
        // Given
        ResetAnswers(Answer(400, message));

        // When
        var result = await Reset().HandleAsync(
            new ResetPasswordCommand { Token = "reset-token", Password = "a-new-password" }, Token);

        // Then
        Assert.Equal([message], result.Errors);
    }

    [UnitFact]
    public async Task GivenAWeakPassword_WhenResetting_ThenAnswers400WithHeimdallsFieldErrors()
    {
        // Given
        ResetAnswers(Answer(400, "Password must be at least 12 characters long.", "Password must contain a digit."));

        // When
        var result = await Reset().HandleAsync(
            new ResetPasswordCommand { Token = "reset-token", Password = "a-new-password" }, Token);

        // Then
        Assert.Equal(["Password must be at least 12 characters long.", "Password must contain a digit."],
            result.Errors);
    }

    [UnitTheory]
    [InlineData(0)]
    [InlineData(500)]
    public async Task GivenHeimdallUnreachable_WhenResetting_ThenAnswers503(int status)
    {
        // Given
        ResetAnswers(status == 0 ? Down() : Answer(status));

        // When
        var result = await Reset().HandleAsync(
            new ResetPasswordCommand { Token = "reset-token", Password = "a-new-password" }, Token);

        // Then
        Assert.Equal([AuthMessages.PasswordRecoveryUnavailable], result.Errors);
    }

    [UnitFact]
    public async Task GivenNoTokenOrPassword_WhenResetting_ThenAnswers400AndHeimdallIsNotCalled()
    {
        // When
        var result = await Reset().HandleAsync(new ResetPasswordCommand(), Token);

        // Then
        Assert.Equal([AuthMessages.ResetTokenRequired, AuthMessages.PasswordRequired], result.Errors);
        _heimdall.VerifyNoOtherCalls();
    }
}
