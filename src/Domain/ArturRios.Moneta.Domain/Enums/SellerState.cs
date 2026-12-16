using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>A seller's state, set by the platform admin (System Requirements Document §4.2, FR-PL-11).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SellerState>))]
public enum SellerState
{
    Active,
    Suspended
}
