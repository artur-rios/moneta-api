using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>A refund's state (§4.12): Pending until its company reports it (FR-RF-08).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RefundState>))]
public enum RefundState
{
    Pending,
    Succeeded,
    Failed
}
