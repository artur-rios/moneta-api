using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>How a payment was made (§4.11).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PaymentKind>))]
public enum PaymentKind
{
    Card,
    Pix,
    PixAutomatico,
    PayPal,
    ManualPix
}
