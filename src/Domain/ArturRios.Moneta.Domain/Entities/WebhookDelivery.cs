using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     One event on its way to one integration's endpoint (UC-15 steps 2 to 5): tried at once, then at growing intervals
///     for up to 3 days (FR-EV-09), each attempt's time, status code and duration kept (FR-EV-10).
/// </summary>
public class WebhookDelivery : Entity<long>
{
    /// <summary>
    ///     The waits after each failed attempt: the tenth and last attempt comes 71 h 36 min after the first, within the
    ///     3 days of FR-EV-09.
    /// </summary>
    public static readonly IReadOnlyList<TimeSpan> RetryDelays =
    [
        TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(30), TimeSpan.FromHours(2),
        TimeSpan.FromHours(5), TimeSpan.FromHours(10), TimeSpan.FromHours(14), TimeSpan.FromHours(20),
        TimeSpan.FromHours(20)
    ];

    public Guid PublicId { get; init; } = Guid.NewGuid();

    public long EventId { get; init; }

    public Event Event { get; init; } = null!;

    public long IntegrationId { get; init; }

    public Integration Integration { get; init; } = null!;

    public WebhookDeliveryState State { get; private set; } = WebhookDeliveryState.Pending;

    public int Attempts { get; private set; }

    /// <summary>When it is due while Pending; past attempts' lease or last value otherwise.</summary>
    public DateTimeOffset NextAttemptAt { get; private set; }

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset? LastAttemptAt { get; private set; }

    /// <summary>The last answer's status; null when the endpoint did not answer.</summary>
    public int? LastStatusCode { get; private set; }

    public int? LastDurationMs { get; private set; }

    /// <summary>A delivery of <paramref name="recorded" /> to <paramref name="integration" />, due at once.</summary>
    public static WebhookDelivery Queue(Event recorded, Integration integration, DateTimeOffset now) => new()
    {
        Event = recorded,
        Integration = integration,
        CreatedAt = now,
        NextAttemptAt = now
    };

    /// <summary>
    ///     Holds it back until <paramref name="until" /> while one scheduler instance sends it (AF-07); the attempt's
    ///     outcome sets the next attempt in its place.
    /// </summary>
    public void Lease(DateTimeOffset until) => NextAttemptAt = until;

    /// <summary>The endpoint answered 2xx.</summary>
    public void Succeeded(DateTimeOffset now, int statusCode, int durationMs)
    {
        Record(now, statusCode, durationMs);
        State = WebhookDeliveryState.Delivered;
    }

    /// <summary>
    ///     Another status, or none in time (AF-01): tried again after the next of <see cref="RetryDelays" />, or given
    ///     up once they are spent.
    /// </summary>
    public void Failed(DateTimeOffset now, int? statusCode, int durationMs)
    {
        Record(now, statusCode, durationMs);

        if (Attempts > RetryDelays.Count)
        {
            State = WebhookDeliveryState.GivenUp;

            return;
        }

        NextAttemptAt = now + RetryDelays[Attempts - 1];
    }

    /// <summary>Its endpoint was removed or its integration deleted (AF-04): no more attempts.</summary>
    public void Stop(DateTimeOffset now)
    {
        State = WebhookDeliveryState.GivenUp;
        NextAttemptAt = now;
    }

    private void Record(DateTimeOffset now, int? statusCode, int durationMs)
    {
        Attempts++;
        LastAttemptAt = now;
        LastStatusCode = statusCode;
        LastDurationMs = durationMs;
    }
}
