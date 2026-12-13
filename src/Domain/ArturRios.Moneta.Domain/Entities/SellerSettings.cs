namespace ArturRios.Moneta.Domain.Entities;

/// <summary>A seller's settings (UC-07): what its Owners and Admins change.</summary>
public sealed record SellerSettings(
    string Name,
    string Country,
    string? TaxNumber,
    int SuspensionDays,
    int RetentionYears,
    bool CustomerCouponCodes);
