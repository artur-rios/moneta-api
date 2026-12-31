using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Payments;

namespace ArturRios.Moneta.Command.Output;

/// <summary>
///     The manual Pix payment as a member's confirmation or rejection left it. <c>payment.returnOutsideMoneta</c> says
///     the money must be returned to the customer outside Moneta (FR-CK-31).
/// </summary>
public class ManualPixPaymentCommandOutput : CommandOutput
{
    public required ManualPixPaymentView Payment { get; init; }
}
