using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>A dispute's state (§4.12): Open until its company reports the outcome (FR-RF-11).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<DisputeState>))]
public enum DisputeState
{
    Open,
    Won,
    Lost
}
