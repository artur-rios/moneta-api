using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>PUT /api/sellers/{sellerId}/settings</c> (UC-07): every setting, as it should be.</summary>
public class UpdateSellerSettingsCommand : BaseCommand
{
    public string? Name { get; set; }

    /// <summary>ISO 3166-1 alpha-2.</summary>
    public string? Country { get; set; }

    /// <summary>A valid CNPJ or CPF when the country is Brazil, with or without punctuation; empty to clear it.</summary>
    public string? TaxNumber { get; set; }

    /// <summary>1 to 90.</summary>
    public int? SuspensionDays { get; set; }

    /// <summary>5 to 100.</summary>
    public int? RetentionYears { get; set; }

    public bool? CustomerCouponCodes { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
