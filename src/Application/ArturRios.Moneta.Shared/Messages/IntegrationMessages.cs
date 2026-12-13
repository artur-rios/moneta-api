using ArturRios.Moneta.Domain.Entities;
using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

/// <summary>A seller's integrations and their API keys (UC-13).</summary>
public static class IntegrationMessages
{
    public const string Retrieved = "Integrations retrieved.";
    public const string Created = "Integration created.";
    public const string Deleted = "Integration deleted.";
    public const string KeyCreated = "API key created. Copy it now: it is not shown again.";
    public const string KeyRevoked = "API key revoked.";

    /// <summary>AF-02.</summary>
    public const string NameRequired = "Name is required.";

    /// <summary>AF-02.</summary>
    public static readonly string NameTooLong = $"Name must be at most {Integration.NameMaxLength} characters.";

    /// <summary>AF-02.</summary>
    public const string NameTaken = "Another integration of this seller already has this name.";

    /// <summary>AF-04: another seller's, deleted, or never created.</summary>
    public const string NotFound = "This integration does not exist in this seller.";

    /// <summary>AF-04.</summary>
    public const string KeyNotFound = "This API key does not exist in this integration.";
}

public static class IntegrationMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>(SellerAccessMessages.StatusCodes)
        {
            [IntegrationMessages.Retrieved] = HttpStatusCodes.Ok,
            [IntegrationMessages.Created] = HttpStatusCodes.Created,
            [IntegrationMessages.Deleted] = HttpStatusCodes.Ok,
            [IntegrationMessages.KeyCreated] = HttpStatusCodes.Created,
            [IntegrationMessages.KeyRevoked] = HttpStatusCodes.Ok,
            [IntegrationMessages.NameRequired] = HttpStatusCodes.BadRequest,
            [IntegrationMessages.NameTooLong] = HttpStatusCodes.BadRequest,
            [IntegrationMessages.NameTaken] = HttpStatusCodes.Conflict,
            [IntegrationMessages.NotFound] = HttpStatusCodes.NotFound,
            [IntegrationMessages.KeyNotFound] = HttpStatusCodes.NotFound
        });
}
