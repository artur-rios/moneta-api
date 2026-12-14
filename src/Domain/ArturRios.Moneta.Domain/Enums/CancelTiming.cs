using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>When a cancellation takes effect (BR-39, FR-SB-26).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CancelTiming>))]
public enum CancelTiming
{
    /// <summary>The default: the subscription gives access until its period ends, and is then Canceled.</summary>
    AtPeriodEnd,

    /// <summary>Canceled now, its open bills voided.</summary>
    Immediately
}
