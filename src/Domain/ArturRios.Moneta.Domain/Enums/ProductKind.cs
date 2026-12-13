using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>What a product is sold as, for good (BR-19, FR-CT-02).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ProductKind>))]
public enum ProductKind
{
    /// <summary>Sold by subscription, its prices monthly or yearly.</summary>
    Plan,

    /// <summary>Sold once.</summary>
    OneOff
}
