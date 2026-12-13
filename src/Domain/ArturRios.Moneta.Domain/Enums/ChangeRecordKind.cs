using System.Text.Json.Serialization;

namespace ArturRios.Moneta.Domain.Enums;

/// <summary>The kind of record a change-history entry is about (System Requirements Document §4.14).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ChangeRecordKind>))]
public enum ChangeRecordKind
{
    PaymentAccount,
    Member,
    Product,
    Price,
    Coupon,
    Subscription,
    Refund,
    ManualPixPayment,
    Integration,
    Settings,
    SellerState
}
