using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>A payment account's state (System Requirements Document §4.5).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<PaymentAccountState>))]
public enum PaymentAccountState
{
    /// <summary>Connected: in the payment orders it can serve.</summary>
    Active,

    /// <summary>Removed by an Owner (UC-10); its payments are kept (FR-PA-13).</summary>
    Removed
}
