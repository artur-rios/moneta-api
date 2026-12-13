using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary>A price's terms as a request gives them (FR-CT-05).</summary>
public abstract class PriceTermsCommand : BaseCommand
{
    /// <summary>In centavos.</summary>
    public long? AmountBrl { get; set; }

    /// <summary>In cents.</summary>
    public long? AmountUsd { get; set; }

    /// <summary><c>Monthly</c> or <c>Yearly</c> for a plan; left out for a one-off product.</summary>
    public string? Interval { get; set; }

    /// <summary>1 to 365 days, plans only.</summary>
    public int? TrialDays { get; set; }

    /// <summary>Plans only; false when left out.</summary>
    public bool? PerSeat { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>POST /api/sellers/{sellerId}/products/{productId}/prices</c> (UC-17 step 1).</summary>
public class CreatePriceCommand : PriceTermsCommand
{
    [JsonIgnore]
    public Guid ProductId { get; set; }
}

/// <summary><c>PUT /api/sellers/{sellerId}/prices/{priceId}</c> (UC-17 step 3): every term, replaced.</summary>
public class UpdatePriceCommand : PriceTermsCommand
{
    [JsonIgnore]
    public Guid PriceId { get; set; }
}

/// <summary><c>POST /api/sellers/{sellerId}/prices/{priceId}/archive</c> (UC-17 step 4).</summary>
public class ArchivePriceCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid PriceId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
