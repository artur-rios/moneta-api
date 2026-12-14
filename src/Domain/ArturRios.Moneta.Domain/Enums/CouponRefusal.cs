namespace ArturRios.Moneta.Domain.Enums;

/// <summary>Why a coupon cannot be applied (FR-CP-04).</summary>
public enum CouponRefusal
{
    Archived,
    Expired,
    UsedUp,
    NotForProduct,
    Currency
}
