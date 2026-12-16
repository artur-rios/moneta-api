using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>A checkout's state (FR-CK-21).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CheckoutState>))]
public enum CheckoutState
{
    Open,
    Processing,
    Paid,
    Failed,
    Expired,
    Canceled
}
