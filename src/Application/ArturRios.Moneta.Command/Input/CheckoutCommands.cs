using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary><c>POST /api/v1/checkouts</c> (UC-19 step 2, FR-CK-01).</summary>
public class OpenCheckoutCommand : BaseCommand
{
    /// <summary>The price bought; required.</summary>
    public Guid? PriceId { get; set; }

    /// <summary>At least 1, the default; above 1 only for a per-seat price.</summary>
    public int? Quantity { get; set; }

    /// <summary>A coupon of the seller, ignoring case.</summary>
    public string? CouponCode { get; set; }

    /// <summary>The seller's customer; or give <see cref="Email" />, not both.</summary>
    public Guid? CustomerId { get; set; }

    public string? Email { get; set; }

    /// <summary>The app's reference for the customer, at most 200 characters.</summary>
    public string? Reference { get; set; }

    /// <summary>At most 20 entries; keys of 1 to 40 characters, values of at most 500. Stored unread.</summary>
    public Dictionary<string, string>? Metadata { get; set; }

    /// <summary>Within 24 hours; 24 hours from now when absent.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    /// <summary>An absolute <c>https</c> address the customer returns to once paid.</summary>
    public string? SuccessUrl { get; set; }

    /// <summary>An absolute <c>https</c> address the customer returns to on leaving.</summary>
    public string? CancelUrl { get; set; }

    /// <summary>The integration of the request's API key.</summary>
    [JsonIgnore]
    public Guid IntegrationId { get; set; }
}

/// <summary><c>POST /api/v1/checkouts/{id}/cancel</c> (UC-25, FR-CK-29).</summary>
public class CancelCheckoutCommand : BaseCommand
{
    /// <summary>The checkout, from the route.</summary>
    [JsonIgnore]
    public Guid CheckoutId { get; set; }

    /// <summary>The integration of the request's API key.</summary>
    [JsonIgnore]
    public Guid IntegrationId { get; set; }
}
