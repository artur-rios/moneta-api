using System.Text.Json.Serialization;
using ArturRios.Mediator.Command;

namespace ArturRios.Moneta.Command.Input;

/// <summary>
///     <c>PUT /api/sellers/{sellerId}/manual-pix</c> (UC-11 step 2): turns manual Pix on with the seller's Pix key and
///     the receiver's name and city a BR Code carries, or changes them while it is on.
/// </summary>
public class TurnManualPixOnCommand : BaseCommand
{
    /// <summary>
    ///     A CPF or CNPJ, with or without punctuation; an email; a phone with its plus sign and country
    ///     (<c>+5511987654321</c>); or a random key, a UUID with its dashes.
    /// </summary>
    public string? PixKey { get; set; }

    /// <summary>At most 25 characters.</summary>
    public string? ReceiverName { get; set; }

    /// <summary>At most 15 characters.</summary>
    public string? ReceiverCity { get; set; }

    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}

/// <summary><c>DELETE /api/sellers/{sellerId}/manual-pix</c> (UC-11 step 4).</summary>
public class TurnManualPixOffCommand : BaseCommand
{
    [JsonIgnore]
    public Guid SellerId { get; set; }

    [JsonIgnore]
    public Guid ActingIdentityId { get; set; }
}
