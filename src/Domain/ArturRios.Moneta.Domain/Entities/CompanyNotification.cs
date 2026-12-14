using ArturRios.Data.Relational.Core.Entities;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A payment company's notification, kept by its event id so each is applied at most once (System Requirements
///     Document §4.14, FR-GW-13). Its body is never stored (NFR-08).
/// </summary>
public class CompanyNotification : Entity<long>
{
    /// <summary>The longest company event id kept.</summary>
    public const int EventIdMaxLength = 255;

    public long PaymentAccountId { get; init; }

    public PaymentAccount PaymentAccount { get; init; } = null!;

    public string CompanyEventId { get; init; } = string.Empty;

    public DateTimeOffset ReceivedAt { get; init; }

    /// <summary>When it was applied; unset while what it names could not be settled yet.</summary>
    public DateTimeOffset? AppliedAt { get; private set; }

    public static CompanyNotification Receive(PaymentAccount account, string eventId, DateTimeOffset now) => new()
    {
        PaymentAccount = account,
        CompanyEventId = eventId,
        ReceivedAt = now
    };

    public void Applied(DateTimeOffset now) => AppliedAt ??= now;
}
