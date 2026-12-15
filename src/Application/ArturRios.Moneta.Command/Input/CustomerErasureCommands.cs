using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/sellers/{sellerId}/customers/{id}/erase</c> (UC-41), on the customer's request.</summary>
public class EraseSellerCustomerCommand : BaseCommand
{
    public Guid SellerId { get; set; }

    public Guid ActingIdentityId { get; set; }

    public Guid CustomerId { get; set; }
}
