using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>A subscription's state (FR-SB-01).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<SubscriptionState>))]
public enum SubscriptionState
{
    Trialing,
    Active,
    PastDue,
    Suspended,
    Canceled
}
