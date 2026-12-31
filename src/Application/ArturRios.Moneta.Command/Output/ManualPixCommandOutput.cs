using ArturRios.Mediator.Command;
using ArturRios.Moneta.Domain.Entities;

namespace ArturRios.Moneta.Command.Output;

/// <summary>
///     A seller's manual Pix as saved: whether it is on, and the key, name and city it has, which it keeps while off.
///     A seller that never turned it on has none of the three.
/// </summary>
public class ManualPixCommandOutput : CommandOutput
{
    public bool On { get; init; }

    /// <summary>As the Pix standard writes it: without punctuation, an email or a random key in lower case.</summary>
    public string? PixKey { get; init; }

    public string? ReceiverName { get; init; }
    public string? ReceiverCity { get; init; }

    public static ManualPixCommandOutput From(ManualPix? manualPix) => manualPix is null
        ? new ManualPixCommandOutput()
        : new ManualPixCommandOutput
        {
            On = manualPix.On,
            PixKey = manualPix.PixKey,
            ReceiverName = manualPix.ReceiverName,
            ReceiverCity = manualPix.ReceiverCity
        };
}
