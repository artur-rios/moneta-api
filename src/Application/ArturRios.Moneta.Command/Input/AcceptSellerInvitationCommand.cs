using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary>
///     <c>POST /api/invitations/{token}/accept</c> for a seller invitation (UC-02): create the seller and become its first
///     Owner.
/// </summary>
public class AcceptSellerInvitationCommand : BaseCommand
{
    /// <summary>The seller's name, at most 100 characters.</summary>
    public string? Name { get; set; }

    /// <summary>The seller's country, an ISO 3166-1 alpha-2 code.</summary>
    public string? Country { get; set; }

    /// <summary>The link's token, from the path.</summary>
    [JsonIgnore]
    public string Token { get; set; } = string.Empty;

    /// <summary>Heimdall's identity of the signed-in person.</summary>
    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }

    /// <summary>The person's Heimdall token, with which their own record, and email, is read.</summary>
    [JsonIgnore]
    public string AccessToken { get; set; } = string.Empty;
}
