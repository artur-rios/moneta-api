using ArturRios.Mediator.Command;
using ArturRios.Moneta.Shared.Catalogue;

namespace ArturRios.Moneta.Command.Output;

/// <summary>A coupon as created or archived.</summary>
public class CouponCommandOutput : CommandOutput
{
    public CouponView? Coupon { get; init; }
}
