using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary>UC-28 step 1: the terms a change asks for; an omitted one keeps the subscription's.</summary>
public abstract class ChangeSubscriptionCommand : BaseCommand
{
    /// <summary>The public identifier of the price to move to, of the subscription's seller.</summary>
    public Guid? PriceId { get; set; }

    /// <summary>The number of seats; left out, a per-seat price keeps the current number, and any other takes 1.</summary>
    public int? Quantity { get; set; }

    /// <summary>The subscription's public identifier, from the path.</summary>
    [JsonIgnore]
    public Guid SubscriptionId { get; set; }
}

/// <summary><c>POST /api/customer-area/subscriptions/{id}/change</c>: by the customer of the session (FR-AU-12).</summary>
public class ChangeCustomerSubscriptionCommand : ChangeSubscriptionCommand
{
    [JsonIgnore]
    public Guid CustomerId { get; set; }
}

/// <summary><c>POST /api/v1/subscriptions/{id}/change</c>: by the seller's app (FR-AU-08).</summary>
public class ChangeAppSubscriptionCommand : ChangeSubscriptionCommand
{
    [JsonIgnore]
    public Guid IntegrationId { get; set; }
}

/// <summary><c>PUT /api/v1/subscriptions/{id}/coupon</c> (FR-CP-07).</summary>
public class SetAppSubscriptionCouponCommand : BaseCommand
{
    public string? CouponCode { get; set; }

    [JsonIgnore]
    public Guid SubscriptionId { get; set; }

    [JsonIgnore]
    public Guid IntegrationId { get; set; }
}

/// <summary><c>DELETE /api/v1/subscriptions/{id}/coupon</c> (FR-CP-07).</summary>
public class RemoveAppSubscriptionCouponCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SubscriptionId { get; set; }

    [JsonIgnore]
    public Guid IntegrationId { get; set; }
}

/// <summary>
///     <c>POST /api/sellers/{sellerId}/subscriptions/{id}/change</c>: an Owner or Admin changes the price, the seats, the
///     coupon or several at once (FR-AU-05).
/// </summary>
public class ChangeSellerSubscriptionCommand : ChangeSubscriptionCommand
{
    /// <summary>A coupon of the seller to set, replacing any other.</summary>
    public string? CouponCode { get; set; }

    /// <summary>Takes the subscription's coupon off.</summary>
    public bool RemoveCoupon { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary>UC-29 step 1: a cancellation, at the end of the period by default, or at once.</summary>
public abstract class CancelSubscriptionCommand : BaseCommand
{
    public Domain.Enums.CancelTiming Timing { get; set; } = Domain.Enums.CancelTiming.AtPeriodEnd;

    [JsonIgnore]
    public Guid SubscriptionId { get; set; }
}

/// <summary><c>POST /api/customer-area/subscriptions/{id}/cancel</c>.</summary>
public class CancelCustomerSubscriptionCommand : CancelSubscriptionCommand
{
    [JsonIgnore]
    public Guid CustomerId { get; set; }
}

/// <summary><c>POST /api/v1/subscriptions/{id}/cancel</c>.</summary>
public class CancelAppSubscriptionCommand : CancelSubscriptionCommand
{
    [JsonIgnore]
    public Guid IntegrationId { get; set; }
}

/// <summary><c>POST /api/sellers/{sellerId}/subscriptions/{id}/cancel</c>.</summary>
public class CancelSellerSubscriptionCommand : CancelSubscriptionCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>POST /api/customer-area/subscriptions/{id}/uncancel</c> (UC-29 step 5).</summary>
public class UncancelCustomerSubscriptionCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SubscriptionId { get; set; }

    [JsonIgnore]
    public Guid CustomerId { get; set; }
}

/// <summary><c>POST /api/v1/subscriptions/{id}/uncancel</c>.</summary>
public class UncancelAppSubscriptionCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SubscriptionId { get; set; }

    [JsonIgnore]
    public Guid IntegrationId { get; set; }
}

/// <summary><c>POST /api/sellers/{sellerId}/subscriptions/{id}/uncancel</c>.</summary>
public class UncancelSellerSubscriptionCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid SubscriptionId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
