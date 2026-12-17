using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/auth/password-recovery</c> (FR-AU-15, UC-45): the address to send a reset link to.</summary>
public class RequestPasswordRecoveryCommand : BaseCommand
{
    public string? Email { get; set; }
}
