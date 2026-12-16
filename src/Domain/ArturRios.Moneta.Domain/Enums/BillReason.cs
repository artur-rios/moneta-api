using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>Why a bill was made (§4.11).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BillReason>))]
public enum BillReason
{
    Checkout,
    Renewal,
    Change,
    OneOff
}
