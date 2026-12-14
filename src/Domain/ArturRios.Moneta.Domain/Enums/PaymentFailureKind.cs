using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>Why a payment failed (FR-GW-14).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PaymentFailureKind>))]
public enum PaymentFailureKind
{
    Decline,
    CompanyFailure
}
