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
