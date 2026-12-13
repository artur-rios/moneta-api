using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary>
///     <c>PUT /api/sellers/{sellerId}/payment-accounts/{id}/credentials</c> (UC-10 step 2): new credentials for the
///     account, its webhook secret included, by field name as the company asks for them.
/// </summary>
public class ReplacePaymentCredentialsCommand : BaseCommand
{
    public Dictionary<string, string?>? Credentials { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid AccountId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>DELETE /api/sellers/{sellerId}/payment-accounts/{id}</c> (UC-10 step 3).</summary>
public class RemovePaymentAccountCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid AccountId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
