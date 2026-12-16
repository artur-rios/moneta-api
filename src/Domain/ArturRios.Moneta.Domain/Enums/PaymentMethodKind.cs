using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>A way to pay that the payment orders are kept for (FR-PA-09): card, and Pix in a later release.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PaymentMethodKind>))]
public enum PaymentMethodKind
{
    Card,

    /// <summary>Through a company; a later release (System Requirements Document §1.2).</summary>
    Pix
}
