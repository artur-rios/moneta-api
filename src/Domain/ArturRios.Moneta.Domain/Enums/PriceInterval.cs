using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>How often a plan's price is charged (BR-19, FR-CT-05).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PriceInterval>))]
public enum PriceInterval
{
    Monthly,
    Yearly
}
