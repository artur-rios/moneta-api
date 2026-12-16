using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>UC-33: how the customer may get a payment back.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<CustomerRefundOption>))]
public enum CustomerRefundOption
{
    /// <summary>Refunded in full on their request, within 7 days of the payment (FR-RF-01).</summary>
    Automatic,

    /// <summary>Only the seller refunds it: 7 days have passed, or it was a manual Pix payment (AF-01, AF-05).</summary>
    AskSeller
}
