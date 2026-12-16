using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>A bill's state (§4.11).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<BillState>))]
public enum BillState
{
    Open,
    Paid,
    Void
}
