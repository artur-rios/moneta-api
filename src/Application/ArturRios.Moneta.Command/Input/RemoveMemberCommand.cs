using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>DELETE /api/sellers/{sellerId}/members/{id}</c> (UC-06): remove a member.</summary>
public class RemoveMemberCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid MemberId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
