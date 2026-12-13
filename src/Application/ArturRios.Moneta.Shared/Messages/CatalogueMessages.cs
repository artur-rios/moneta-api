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
