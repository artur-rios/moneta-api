using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>PUT /api/sellers/{sellerId}/members/{id}/role</c> (UC-06): give a member another role.</summary>
public class ChangeMemberRoleCommand : BaseCommand
{
    /// <summary>Owner, Admin or Viewer, in any case.</summary>
    public string? Role { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid MemberId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
