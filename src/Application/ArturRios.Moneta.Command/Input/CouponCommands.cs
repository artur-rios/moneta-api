using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/sellers/{sellerId}/coupons</c> (UC-18 step 2).</summary>
public class CreateCouponCommand : BaseCommand
{
    /// <summary>At most 50 letters, digits, hyphens and underscores; unique in the seller ignoring case.</summary>
    public string? Code { get; set; }

    /// <summary>Above 0 and at most 100, with at most two decimals; or <see cref="AmountOff" />.</summary>
    public decimal? PercentOff { get; set; }

    /// <summary>In minor units of <see cref="Currency" />; or <see cref="PercentOff" />.</summary>
    public long? AmountOff { get; set; }

    /// <summary><c>BRL</c> or <c>USD</c>, with <see cref="AmountOff" /> only.</summary>
    public string? Currency { get; set; }

    /// <summary><c>Once</c>, <c>Repeating</c> or <c>Forever</c>.</summary>
    public string? Duration { get; set; }

    /// <summary>At least 1, for a <c>Repeating</c> coupon only.</summary>
    public int? DurationPeriods { get; set; }

    /// <summary>Optional, in the future.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>Optional, at least 1.</summary>
    public int? MaxUses { get; set; }

    /// <summary>The products it applies to; none means every product.</summary>
    public List<Guid>? Products { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>POST /api/sellers/{sellerId}/coupons/{couponId}/archive</c> (UC-18 step 4).</summary>
public class ArchiveCouponCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid CouponId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
