namespace ArturRios.Moneta.Shared.Messages;

/// <summary>UC-35: the seller's disputes.</summary>
public static class DisputeMessages
{
    /// <summary>Step 5 (FR-RF-13).</summary>
    public const string Retrieved = "The disputes were retrieved.";

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>(
        SellerAccessMessages.StatusCodes)
    {
        [Retrieved] = 200
    };
}
