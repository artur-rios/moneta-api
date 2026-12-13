using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>For how many of a subscription's bills a coupon takes its discount off (BR-25, FR-CP-01).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CouponDuration>))]
public enum CouponDuration
{
    /// <summary>The first bill only.</summary>
    Once,

    /// <summary>A number of periods.</summary>
    Repeating,

    /// <summary>Every bill.</summary>
    Forever
}
