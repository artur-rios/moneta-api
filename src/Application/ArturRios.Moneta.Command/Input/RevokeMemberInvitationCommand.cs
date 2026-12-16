using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>DELETE /api/sellers/{sellerId}/member-invitations/{id}</c> (UC-04): revoke an open member invitation.</summary>
public class RevokeMemberInvitationCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid InvitationId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
