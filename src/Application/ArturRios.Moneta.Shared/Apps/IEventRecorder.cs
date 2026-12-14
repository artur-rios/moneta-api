using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Shared.Apps;

/// <summary>
///     Records the events apps are told of (UC-15 step 1, FR-EV-05), with a delivery to each of the seller's integrations
///     that has an endpoint (FR-EV-06), or to none (AF-03). Nothing is saved here: the event is saved with the change it
///     reports, in the same transaction, so neither exists without the other.
/// </summary>
public interface IEventRecorder
{
    /// <param name="seller">The seller the event belongs to.</param>
    /// <param name="type">One of <see cref="EventTypes.All" />.</param>
    /// <param name="data">The object it concerns, as the App API returns it: never a secret nor card data (FR-EV-12).</param>
    /// <param name="cancellationToken">Cancels the lookup of the integrations.</param>
    Task<Event> RecordAsync(Seller seller, string type, object data, CancellationToken cancellationToken);
}
