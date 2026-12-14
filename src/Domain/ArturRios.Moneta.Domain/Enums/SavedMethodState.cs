using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>Whether a saved method can be charged (FR-PM-09).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SavedMethodState>))]
public enum SavedMethodState
{
    Usable,
    Unusable
}
