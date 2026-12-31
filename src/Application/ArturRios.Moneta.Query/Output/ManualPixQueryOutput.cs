using ArturRios.Mediator.Query;
using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Query.Output;

/// <summary>
///     A seller's manual Pix: whether it is on, and the key, name and city it has, which it keeps while off. A seller
///     that never turned it on is off and has none of the three.
/// </summary>
public class ManualPixQueryOutput : QueryOutput
{
    public bool On { get; init; }

    /// <summary>As the Pix standard writes it: without punctuation, an email or a random key in lower case.</summary>
    public string? PixKey { get; init; }

    public string? ReceiverName { get; init; }
    public string? ReceiverCity { get; init; }

    public static ManualPixQueryOutput From(ManualPix? manualPix) => manualPix is null
        ? new ManualPixQueryOutput()
        : new ManualPixQueryOutput
        {
            On = manualPix.On,
            PixKey = manualPix.PixKey,
            ReceiverName = manualPix.ReceiverName,
            ReceiverCity = manualPix.ReceiverCity
        };
}
