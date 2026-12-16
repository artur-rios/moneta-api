using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/sellers/{sellerId}/payments/{id}/refunds</c> (UC-34).</summary>
public class RefundPaymentCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid PaymentId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }

    /// <summary>What to refund, in the payment's currency's minor units; left out, whatever remains.</summary>
    public long? Amount { get; set; }
}

/// <summary><c>POST /api/customer-area/payments/{id}/refund</c> (UC-33): no body.</summary>
public class RequestCustomerRefundCommand : BaseCommand
{
    [JsonIgnore]
    public Guid CustomerId { get; set; }

    [JsonIgnore]
    public Guid PaymentId { get; set; }
}
