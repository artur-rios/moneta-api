using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/platform/seller-invitations</c> (UC-01): invite an address to create a seller.</summary>
public class InviteSellerCommand : BaseCommand
{
    /// <summary>The invitee's address.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Heimdall's identity of the platform admin sending it.</summary>
    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
