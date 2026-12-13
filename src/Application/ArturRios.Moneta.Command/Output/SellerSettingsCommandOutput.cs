using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Command.Output;

/// <summary>A seller's settings as saved.</summary>
public class SellerSettingsCommandOutput : CommandOutput
{
    public string Name { get; init; } = string.Empty;
    public string Country { get; init; } = string.Empty;
    public string? TaxNumber { get; init; }
    public int SuspensionDays { get; init; }
    public int RetentionYears { get; init; }
    public bool CustomerCouponCodes { get; init; }
    public bool InvoicesOn { get; init; }

    public static SellerSettingsCommandOutput From(Seller seller) => new()
    {
        Name = seller.Name,
        Country = seller.Country,
        TaxNumber = seller.TaxNumber,
        SuspensionDays = seller.SuspensionDays,
        RetentionYears = seller.RetentionYears,
        CustomerCouponCodes = seller.CustomerCouponCodes,
        InvoicesOn = seller.InvoicesOn
    };
}
