using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>PUT /api/sellers/{sellerId}/payment-orders</c> (UC-09): orders to set; those not given stay as they are.</summary>
public class ChangePaymentOrdersCommand : BaseCommand
{
    public List<PaymentOrderInput>? Orders { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary>One order: every active account that serves its method and currency, first to last.</summary>
public class PaymentOrderInput
{
    public PaymentMethodKind Method { get; set; }

    public string? Currency { get; set; }

    public List<Guid>? Accounts { get; set; }
}
