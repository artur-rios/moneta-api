using System.Text.Json;
using ArturRios.Data.Relational.Core.Entities;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Domain.Entities;

/// <summary>
///     A seller's manual Pix (System Requirements Document §4.5, BR-15): the seller's own Pix key and the receiver's name
///     and city a BR Code carries, and whether it is on (FR-PA-14). A seller has at most one, made the first time an
///     Owner turns it on; its <see cref="Entity{T}.Id" /> is the seller's, the table's <c>seller_id</c>.
///     Turning it off changes <see cref="On" /> and nothing else: the row, its key and whatever was paid through it stay
///     (UC-11 AF-03).
/// </summary>
public class ManualPix : Entity<long>
{
    /// <summary>The longest receiver's name a BR Code carries (its field 59).</summary>
    public const int ReceiverNameMaxLength = 25;

    /// <summary>The longest receiver's city a BR Code carries (its field 60).</summary>
    public const int ReceiverCityMaxLength = 15;

    private static readonly JsonSerializerOptions s_json = new(JsonSerializerDefaults.Web);

    public Seller Seller { get; init; } = null!;

    /// <summary>The seller's Pix key, as <see cref="PixKeys.Normalize" /> writes it.</summary>
    public string PixKey { get; private set; } = string.Empty;

    /// <summary>The name in the BR Code.</summary>
    public string ReceiverName { get; private set; } = string.Empty;

    /// <summary>The city in the BR Code.</summary>
    public string ReceiverCity { get; private set; } = string.Empty;

    /// <summary>Whether checkouts may offer manual Pix (UC-24).</summary>
    public bool On { get; private set; }

    /// <summary>
    ///     UC-11 step 2, for a seller that never had manual Pix: on, with its key normalized and the name and city
    ///     trimmed, recorded in the seller's change history (FR-RP-04). The caller validates what it gives.
    /// </summary>
    public static ManualPix TurnOnFor(Seller seller, string pixKey, string receiverName, string receiverCity,
        Guid actor, DateTimeOffset now)
    {
        var manualPix = new ManualPix { Seller = seller };

        manualPix.Set(pixKey, receiverName, receiverCity);
        seller.Changes.Add(manualPix.Entry(actor, null, now));

        return manualPix;
    }

    /// <summary>
    ///     UC-11 step 2, again: on, with the key, name and city given. False, and nothing recorded, when it is on with
    ///     exactly these already.
    /// </summary>
    public bool TurnOn(string pixKey, string receiverName, string receiverCity, Guid actor, DateTimeOffset now)
    {
        var before = HistoryJson();

        Set(pixKey, receiverName, receiverCity);

        if (HistoryJson() == before)
        {
            return false;
        }

        Seller.Changes.Add(Entry(actor, before, now));

        return true;
    }

    /// <summary>
    ///     UC-11 step 4: off, keeping the key, the name and the city. False, and nothing recorded, when it is off
    ///     already.
    /// </summary>
    public bool TurnOff(Guid actor, DateTimeOffset now)
    {
        if (!On)
        {
            return false;
        }

        var before = HistoryJson();

        On = false;
        Seller.Changes.Add(Entry(actor, before, now));

        return true;
    }

    private void Set(string pixKey, string receiverName, string receiverCity)
    {
        PixKey = PixKeys.Normalize(pixKey) ?? throw new ArgumentException("Not a Pix key.", nameof(pixKey));
        ReceiverName = receiverName.Trim();
        ReceiverCity = receiverCity.Trim();
        On = true;
    }

    private string HistoryJson() => JsonSerializer.Serialize(new
    {
        manualPix = new
        {
            on = On,
            pixKey = PixKey,
            receiverName = ReceiverName,
            receiverCity = ReceiverCity
        }
    }, s_json);

    /// <summary>
    ///     A payment-account change of the seller, as a payment order's is (System Requirements Document §5.4): manual
    ///     Pix has no identifier of its own.
    /// </summary>
    private ChangeEntry Entry(Guid actor, string? before, DateTimeOffset now) => new()
    {
        Seller = Seller,
        Actor = actor,
        RecordKind = ChangeRecordKind.PaymentAccount,
        RecordId = Seller.PublicId,
        Before = before,
        After = HistoryJson(),
        At = now
    };
}
