namespace ArturRios.Moneta.Shared.Messages;

/// <summary>UC-44: the seller's change history.</summary>
public static class ChangeHistoryMessages
{
    /// <summary>Step 4 (FR-RP-05).</summary>
    public const string Retrieved = "The change history was retrieved.";

    /// <summary>AF-02.</summary>
    public const string KindUnknown = "The kind of record is unknown.";

    /// <summary>AF-02.</summary>
    public const string PeriodInvalid = "The period must end on or after the day it starts.";

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>(
        SellerAccessMessages.StatusCodes)
    {
        [Retrieved] = 200,
        [KindUnknown] = 400,
        [PeriodInvalid] = 400
    };
}
