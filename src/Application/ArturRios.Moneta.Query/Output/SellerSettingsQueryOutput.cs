using ArturRios.Mediator.Query;
using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Query.Output;

/// <summary>A seller's settings, and whether it issues invoices, which UC-12 turns on and off.</summary>
public class SellerSettingsQueryOutput : QueryOutput
{
    public string Name { get; init; } = string.Empty;
    public string Country { get; init; } = string.Empty;
    public string? TaxNumber { get; init; }
    public int SuspensionDays { get; init; }
    public int RetentionYears { get; init; }
    public bool CustomerCouponCodes { get; init; }
    public bool InvoicesOn { get; init; }

    public static SellerSettingsQueryOutput From(Seller seller) => new()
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
