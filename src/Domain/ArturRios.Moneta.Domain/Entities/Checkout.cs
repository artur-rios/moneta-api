using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>What an app opens a checkout with (FR-CK-01), already checked against the seller's catalogue.</summary>
public sealed record CheckoutTerms(
    Price Price,
    int Quantity,
    Coupon? Coupon,
    Customer? Customer,
    string? Email,
    string? Reference,
    IReadOnlyDictionary<string, string> Metadata,
    string SuccessUrl,
    string CancelUrl,
    DateTimeOffset ExpiresAt);

/// <summary>
///     A checkout an app opens for one price (System Requirements Document §4.9), paid on its page by anyone holding its
///     public identifier (FR-AU-13). Its currency and total are set once the customer's billing country is known
///     (FR-CK-08).
/// </summary>
public class Checkout : Entity<long>
{
    public const int UrlMaxLength = 2000;
    public const int MetadataMaxEntries = 20;
    public const int MetadataKeyMaxLength = 40;
    public const int MetadataValueMaxLength = 500;

    /// <summary>The longest a checkout stays open (FR-CK-01).</summary>
    public static readonly TimeSpan MaxLifetime = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long SellerId { get; init; }

    public Seller Seller { get; init; } = null!;

    public long IntegrationId { get; init; }

    public Integration Integration { get; init; } = null!;

    public long PriceId { get; init; }

    public Price Price { get; init; } = null!;

    public int Quantity { get; init; }

    public long? CouponId { get; private set; }

    public Coupon? Coupon { get; private set; }

    public long? CustomerId { get; private set; }

    public Customer? Customer { get; private set; }

    /// <summary>The email the app gave or the customer typed.</summary>
    public string? Email { get; private set; }

    /// <summary>The app's reference for the customer (FR-CU-02).</summary>
    public string? Reference { get; init; }

    /// <summary>The app's metadata as a JSON object, stored unread (FR-CK-34).</summary>
    public string Metadata { get; init; } = "{}";

    public string? Currency { get; private set; }

    public CheckoutState State { get; private set; }

    public string SuccessUrl { get; init; } = string.Empty;

    public string CancelUrl { get; init; } = string.Empty;

    public DateTimeOffset ExpiresAt { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public long? SubscriptionId { get; private set; }

    public long? BillId { get; private set; }

    /// <summary>A return address (FR-CK-01): absolute, <c>https</c>, with a host, at most 2000 characters.</summary>
    public static bool IsValidReturnUrl(string? url) =>
        url is not null
        && url.Length <= UrlMaxLength
        && Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps
        && !string.IsNullOrEmpty(uri.Host);

    public IReadOnlyDictionary<string, string> MetadataEntries =>
        JsonSerializer.Deserialize<Dictionary<string, string>>(Metadata, s_json) ?? [];

    /// <summary>UC-19 step 7: the checkout, Open; the price is used from now on, so it no longer changes (FR-CT-07).</summary>
    public static Checkout Open(Integration integration, CheckoutTerms terms, DateTimeOffset now)
    {
        terms.Price.MarkUsed(now);

        return new Checkout
        {
            Seller = integration.Seller,
            Integration = integration,
            Price = terms.Price,
            Quantity = terms.Quantity,
            Coupon = terms.Coupon,
            Customer = terms.Customer,
            Email = terms.Email,
            Reference = terms.Reference,
            Metadata = JsonSerializer.Serialize(terms.Metadata, s_json),
            State = CheckoutState.Open,
            SuccessUrl = terms.SuccessUrl,
            CancelUrl = terms.CancelUrl,
            ExpiresAt = terms.ExpiresAt,
            CreatedAt = now
        };
    }
}
