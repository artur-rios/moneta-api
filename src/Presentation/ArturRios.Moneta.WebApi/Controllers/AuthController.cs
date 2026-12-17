using ArturRios.Mediator.Command;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.WebApi.RateLimiting;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     The sign-in relay (FR-AU-01, System Requirements Document §5.1): members and the platform admin sign in through
///     Heimdall, and Moneta keeps no password. Heimdall's tokens last an hour and have no refresh: the UI signs in again
///     when one expires, and signs out by forgetting it.
/// </summary>
[Route("api/auth")]
[AllowAnonymous]
[EnableRateLimiting(RateLimitingConfiguration.AnonymousAddressPolicy)]
public class AuthController(CommandMediator commandMediator) : Controller
{
    /// <summary>Signs in with an email and a password: a token, or a second-factor challenge to answer.</summary>
    [HttpPost("sign-in")]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<SignInCommandOutput?>>> SignIn([FromBody] SignInCommand command) =>
        (await commandMediator.ExecuteCommandAsync<SignInCommand, SignInCommandOutput>(command))
        .ToActionResult(statusMap: AuthMessageMap.StatusCodes);

    /// <summary>Answers a second-factor challenge with a code, or a recovery code.</summary>
    [HttpPost("two-factor/verify")]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<SignInCommandOutput?>>> VerifyTwoFactor(
        [FromBody] VerifyTwoFactorCommand command) =>
        (await commandMediator.ExecuteCommandAsync<VerifyTwoFactorCommand, SignInCommandOutput>(command))
        .ToActionResult(statusMap: AuthMessageMap.StatusCodes);

    /// <summary>Emails a second-factor challenge's code again.</summary>
    [HttpPost("two-factor/resend")]
    [ProducesResponseType<DataOutput<ResendTwoFactorCodeCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ResendTwoFactorCodeCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<ResendTwoFactorCodeCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<ResendTwoFactorCodeCommandOutput>>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<DataOutput<ResendTwoFactorCodeCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<ResendTwoFactorCodeCommandOutput?>>> ResendTwoFactorCode(
        [FromBody] ResendTwoFactorCodeCommand command) =>
        (await commandMediator.ExecuteCommandAsync<ResendTwoFactorCodeCommand, ResendTwoFactorCodeCommandOutput>(
            command)).ToActionResult(statusMap: AuthMessageMap.StatusCodes);

    /// <summary>Signs in with a Google ID token, in Moneta's scope.</summary>
    [HttpPost("google")]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<DataOutput<SignInCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<SignInCommandOutput?>>> Google([FromBody] GoogleSignInCommand command) =>
        (await commandMediator.ExecuteCommandAsync<GoogleSignInCommand, SignInCommandOutput>(command))
        .ToActionResult(statusMap: AuthMessageMap.StatusCodes);

    /// <summary>
    ///     Asks for a password-reset link (FR-AU-15): 202 with the same message whatever the address, an unknown one
    ///     included. The link, from Moneta's sender, opens moneta-ui's reset page.
    /// </summary>
    [HttpPost("password-recovery")]
    [ProducesResponseType<DataOutput<PasswordCommandOutput>>(StatusCodes.Status202Accepted)]
    [ProducesResponseType<DataOutput<PasswordCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<PasswordCommandOutput>>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<DataOutput<PasswordCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<PasswordCommandOutput?>>> RequestPasswordRecovery(
        [FromBody] RequestPasswordRecoveryCommand command) =>
        (await commandMediator.ExecuteCommandAsync<RequestPasswordRecoveryCommand, PasswordCommandOutput>(command))
        .ToActionResult(statusMap: AuthMessageMap.StatusCodes);

    /// <summary>
    ///     Sets a new password with the reset link's token (FR-AU-16). 400 with Heimdall's message for an invalid,
    ///     expired or used token, or a password that breaks its rules.
    /// </summary>
    [HttpPost("password-reset")]
    [ProducesResponseType<DataOutput<PasswordCommandOutput>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<PasswordCommandOutput>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<PasswordCommandOutput>>(StatusCodes.Status429TooManyRequests)]
    [ProducesResponseType<DataOutput<PasswordCommandOutput>>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<DataOutput<PasswordCommandOutput?>>> ResetPassword(
        [FromBody] ResetPasswordCommand command) =>
        (await commandMediator.ExecuteCommandAsync<ResetPasswordCommand, PasswordCommandOutput>(command))
        .ToActionResult(statusMap: AuthMessageMap.StatusCodes);
}
