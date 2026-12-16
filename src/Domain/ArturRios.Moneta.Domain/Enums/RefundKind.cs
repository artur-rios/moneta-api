using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>Who asked for a refund (§4.12): the customer within 7 days, or Moneta itself, automatically; a member.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<RefundKind>))]
public enum RefundKind
{
    Automatic,
    Seller,
    ManualPixRecorded
}
