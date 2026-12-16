using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>A saved payment method's kind (§4.8).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SavedMethodKind>))]
public enum SavedMethodKind
{
    Card,
    PayPal,
    PixAutomatico
}
