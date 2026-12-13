using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/sellers/{sellerId}/payment-accounts</c> (UC-08): an account at a company, by its credentials.</summary>
public class ConnectPaymentAccountCommand : BaseCommand
{
    /// <summary>The company, as <c>GET /api/payment-companies</c> names it, such as <c>stripe</c>.</summary>
    public string? Company { get; set; }

    /// <summary>Each credential field the company asks for, by its name; others are ignored.</summary>
    public Dictionary<string, string?>? Credentials { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
