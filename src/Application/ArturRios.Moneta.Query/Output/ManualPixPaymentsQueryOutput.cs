using ArturRios.Mediator.Query;
using ArturRios.Moneta.Shared.Payments;

namespace ArturRios.Moneta.Query.Output;

/// <summary>The seller's manual Pix payments waiting for a member's answer, the one waiting longest first.</summary>
public class ManualPixPaymentsQueryOutput : QueryOutput
{
    public IReadOnlyList<ManualPixPaymentView> Payments { get; init; } = [];

    /// <summary>More are waiting than the list shows: they appear as those shown are confirmed or rejected.</summary>
    public bool More { get; init; }
}
