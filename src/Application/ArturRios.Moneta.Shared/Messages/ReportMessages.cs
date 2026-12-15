namespace ArturRios.Moneta.Shared.Messages;

/// <summary>UC-43: the seller area's reports.</summary>
public static class ReportMessages
{
    /// <summary>Step 2 (FR-RP-01).</summary>
    public const string ChargedRetrieved = "What was charged, refunded and kept was retrieved.";

    /// <summary>Step 3 (FR-RP-02).</summary>
    public const string FailuresRetrieved = "The failed payments and troubled subscriptions were retrieved.";

    /// <summary>Step 4 (FR-RP-03).</summary>
    public const string DueRetrieved = "What is due was retrieved.";

    /// <summary>AF-02.</summary>
    public const string PeriodInvalid = "The period must end on or after the day it starts.";

    public static readonly IReadOnlyDictionary<string, int> StatusCodes = new Dictionary<string, int>(
        SellerAccessMessages.StatusCodes)
    {
        [ChargedRetrieved] = 200,
        [FailuresRetrieved] = 200,
        [DueRetrieved] = 200,
        [PeriodInvalid] = 400
    };
}
