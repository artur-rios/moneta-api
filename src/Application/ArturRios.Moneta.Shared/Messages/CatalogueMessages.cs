using ArturRios.Moneta.Domain.Entities;
using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

/// <summary>A seller's products (UC-16).</summary>
public static class ProductMessages
{
    public const string Retrieved = "Products retrieved.";
    public const string Created = "Product created.";
    public const string Saved = "Product saved.";
    public const string Archived = "Product archived.";

    public const string NameRequired = "Name is required.";
    public static readonly string NameTooLong = $"Name must be at most {Product.NameMaxLength} characters.";

    public static readonly string DescriptionTooLong =
        $"Description must be at most {Product.DescriptionMaxLength} characters.";

    /// <summary>AF-02.</summary>
    public const string KindInvalid = "Kind must be Plan or OneOff.";

    /// <summary>AF-03 (FR-CT-02).</summary>
    public const string KindUnchangeable = "A product's kind cannot change.";

    /// <summary>AF-04.</summary>
    public const string NotFound = "This product does not exist in this seller.";
}

public static class ProductMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>(SellerAccessMessages.StatusCodes)
        {
            [ProductMessages.Retrieved] = HttpStatusCodes.Ok,
            [ProductMessages.Created] = HttpStatusCodes.Created,
            [ProductMessages.Saved] = HttpStatusCodes.Ok,
            [ProductMessages.Archived] = HttpStatusCodes.Ok,
            [ProductMessages.NameRequired] = HttpStatusCodes.BadRequest,
            [ProductMessages.NameTooLong] = HttpStatusCodes.BadRequest,
            [ProductMessages.DescriptionTooLong] = HttpStatusCodes.BadRequest,
            [ProductMessages.KindInvalid] = HttpStatusCodes.BadRequest,
            [ProductMessages.KindUnchangeable] = HttpStatusCodes.BadRequest,
            [ProductMessages.NotFound] = HttpStatusCodes.NotFound
        });
}

/// <summary>A product's prices (UC-17).</summary>
public static class PriceMessages
{
    public const string Created = "Price created.";
    public const string Saved = "Price saved.";
    public const string Archived = "Price archived.";

    /// <summary>AF-02.</summary>
    public const string AmountRequired = "A price needs an amount in BRL, in USD or both.";

    /// <summary>AF-02.</summary>
    public const string AmountNotPositive = "Amounts must be greater than zero.";

    public const string IntervalInvalid = "Interval must be Monthly or Yearly.";

    /// <summary>AF-04.</summary>
    public static readonly string TrialOutOfRange =
        $"A trial must be {Price.MinTrialDays} to {Price.MaxTrialDays} days.";

    /// <summary>AF-03 (FR-CT-06).</summary>
    public const string PlanNeedsInterval = "A plan's price needs a Monthly or Yearly interval.";

    /// <summary>AF-03 (FR-CT-06).</summary>
    public const string OneOffHasPlanTerms = "A one-off product's price cannot have an interval, a trial or seats.";

    /// <summary>AF-05 (FR-CT-07).</summary>
    public const string Used =
        "A checkout has used this price, so it cannot change. Create a new price and archive this one.";

    /// <summary>BR-21: a price on an archived product could never be sold.</summary>
    public const string ProductArchived = "This product is archived.";

    /// <summary>AF-06.</summary>
    public const string NotFound = "This price does not exist in this seller.";
}

public static class PriceMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>(SellerAccessMessages.StatusCodes)
        {
            [PriceMessages.Created] = HttpStatusCodes.Created,
            [PriceMessages.Saved] = HttpStatusCodes.Ok,
            [PriceMessages.Archived] = HttpStatusCodes.Ok,
            [PriceMessages.AmountRequired] = HttpStatusCodes.BadRequest,
            [PriceMessages.AmountNotPositive] = HttpStatusCodes.BadRequest,
            [PriceMessages.IntervalInvalid] = HttpStatusCodes.BadRequest,
            [PriceMessages.TrialOutOfRange] = HttpStatusCodes.BadRequest,
            [PriceMessages.PlanNeedsInterval] = HttpStatusCodes.BadRequest,
            [PriceMessages.OneOffHasPlanTerms] = HttpStatusCodes.BadRequest,
            [PriceMessages.Used] = HttpStatusCodes.Conflict,
            [PriceMessages.ProductArchived] = HttpStatusCodes.Conflict,
            [PriceMessages.NotFound] = HttpStatusCodes.NotFound,
            [ProductMessages.NotFound] = HttpStatusCodes.NotFound
        });
}

/// <summary>A seller's coupons (UC-18).</summary>
public static class CouponMessages
{
    public const string Retrieved = "Coupons retrieved.";
    public const string Created = "Coupon created.";
    public const string Archived = "Coupon archived.";

    public const string CodeRequired = "Code is required.";

    /// <summary>AF-03.</summary>
    public static readonly string CodeInvalid =
        $"Code must be at most {Coupon.CodeMaxLength} letters, digits, hyphens and underscores.";

    /// <summary>AF-02 (FR-CP-02).</summary>
    public const string CodeTaken = "This code is already used in this seller.";

    /// <summary>AF-04: neither or both.</summary>
    public const string DiscountRequired = "A coupon takes either a percentage or an amount off.";

    /// <summary>AF-04.</summary>
    public const string PercentInvalid =
        "The percentage must be above 0 and at most 100, with at most two decimals.";

    /// <summary>AF-04.</summary>
    public const string AmountInvalid = "The amount off must be greater than zero.";

    /// <summary>AF-04.</summary>
    public const string CurrencyInvalid = "An amount off needs its currency, BRL or USD.";

    public const string CurrencyWithoutAmount = "Only an amount off takes a currency.";

    public const string DurationInvalid = "Duration must be Once, Repeating or Forever.";

    /// <summary>AF-05.</summary>
    public const string PeriodsInvalid = "A repeating coupon needs at least 1 period.";

    public const string PeriodsWithoutRepeating = "Only a repeating coupon takes a number of periods.";

    /// <summary>AF-05.</summary>
    public const string ExpiryPast = "The expiry must be in the future.";

    public const string MaxUsesInvalid = "The limit of uses must be at least 1.";

    /// <summary>AF-06; answered 400, the map's default.</summary>
    public static string ProductUnknown(Guid id) => $"Product {id} does not exist in this seller.";

    public const string NotFound = "This coupon does not exist in this seller.";
}

public static class CouponMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>(SellerAccessMessages.StatusCodes)
        {
            [CouponMessages.Retrieved] = HttpStatusCodes.Ok,
            [CouponMessages.Created] = HttpStatusCodes.Created,
            [CouponMessages.Archived] = HttpStatusCodes.Ok,
            [CouponMessages.CodeRequired] = HttpStatusCodes.BadRequest,
            [CouponMessages.CodeInvalid] = HttpStatusCodes.BadRequest,
            [CouponMessages.CodeTaken] = HttpStatusCodes.Conflict,
            [CouponMessages.DiscountRequired] = HttpStatusCodes.BadRequest,
            [CouponMessages.PercentInvalid] = HttpStatusCodes.BadRequest,
            [CouponMessages.AmountInvalid] = HttpStatusCodes.BadRequest,
            [CouponMessages.CurrencyInvalid] = HttpStatusCodes.BadRequest,
            [CouponMessages.CurrencyWithoutAmount] = HttpStatusCodes.BadRequest,
            [CouponMessages.DurationInvalid] = HttpStatusCodes.BadRequest,
            [CouponMessages.PeriodsInvalid] = HttpStatusCodes.BadRequest,
            [CouponMessages.PeriodsWithoutRepeating] = HttpStatusCodes.BadRequest,
            [CouponMessages.ExpiryPast] = HttpStatusCodes.BadRequest,
            [CouponMessages.MaxUsesInvalid] = HttpStatusCodes.BadRequest,
            [CouponMessages.NotFound] = HttpStatusCodes.NotFound
        });
}
