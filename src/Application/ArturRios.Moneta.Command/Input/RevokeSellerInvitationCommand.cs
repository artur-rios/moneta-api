using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>DELETE /api/platform/seller-invitations/{id}</c> (UC-01): revoke an open seller invitation.</summary>
public class RevokeSellerInvitationCommand : BaseCommand
{
    [JsonIgnore]
    public Guid InvitationId { get; set; }
}
