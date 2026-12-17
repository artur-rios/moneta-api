using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary>
///     <c>POST /api/invitations/{token}/account</c> (FR-AU-14): the invitee's name and password, to create their account
///     in Moneta's scope for the invitation's address. The password is relayed to Heimdall and kept nowhere.
/// </summary>
public class CreateInvitationAccountCommand : BaseCommand
{
    public string? Name { get; set; }

    public string? Password { get; set; }

    /// <summary>The link's token, from the path.</summary>
    [JsonIgnore]
    public string Token { get; set; } = string.Empty;
}
