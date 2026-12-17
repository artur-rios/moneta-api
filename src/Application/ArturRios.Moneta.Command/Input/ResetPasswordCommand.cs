using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary>
///     <c>POST /api/auth/password-reset</c> (FR-AU-16, UC-45): the token from the reset email's link, and the new
///     password, relayed to Heimdall and kept nowhere.
/// </summary>
public class ResetPasswordCommand : BaseCommand
{
    public string? Token { get; set; }

    public string? Password { get; set; }
}
