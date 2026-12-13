using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Command.Input;

/// <summary>
///     <c>POST /api/platform/sellers/{id}/suspend</c> and <c>…/reactivate</c> (UC-03): the platform admin moves a seller to
///     <see cref="State" />.
/// </summary>
public class ChangeSellerStateCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public SellerState State { get; set; }

    /// <summary>The platform admin's Heimdall identity, recorded in the seller's change history.</summary>
    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
