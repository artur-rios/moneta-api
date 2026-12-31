using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary>A member's answer to one pending manual Pix payment of their seller (UC-24 step 6).</summary>
public abstract class ManualPixPaymentCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid PaymentId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary>
///     <c>POST /api/sellers/{sellerId}/manual-pix-payments/{id}/confirm</c> (UC-24 steps 6 and 7): the member found
///     the money in the seller's bank account.
/// </summary>
public class ConfirmManualPixPaymentCommand : ManualPixPaymentCommand;

/// <summary>
///     <c>POST /api/sellers/{sellerId}/manual-pix-payments/{id}/reject</c> (UC-24 AF-02): the member did not find the
///     money.
/// </summary>
public class RejectManualPixPaymentCommand : ManualPixPaymentCommand;
