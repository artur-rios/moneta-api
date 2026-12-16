using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/sellers/{sellerId}/member-invitations</c> (UC-04): invite an address to join the seller.</summary>
public class InviteMemberCommand : BaseCommand
{
    /// <summary>The invitee's address.</summary>
    public string Email { get; set; } = string.Empty;

    /// <summary>Owner, Admin or Viewer (any case): the role given on acceptance.</summary>
    public string? Role { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    /// <summary>Heimdall's identity of the Owner sending it.</summary>
    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
