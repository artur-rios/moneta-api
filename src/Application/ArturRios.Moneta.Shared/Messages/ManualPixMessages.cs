using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

/// <summary>A seller's manual Pix (UC-11).</summary>
public static class ManualPixMessages
{
    public const string Retrieved = "Manual Pix retrieved.";
    public const string TurnedOn = "Manual Pix turned on.";
    public const string TurnedOff = "Manual Pix turned off.";

    public const string PixKeyRequired = "Pix key is required.";

    /// <summary>AF-02.</summary>
    public const string PixKeyInvalid = "Pix key must be a valid CPF, CNPJ, email, phone or random key.";

    public const string ReceiverNameRequired = "Receiver's name is required.";
    public const string ReceiverCityRequired = "Receiver's city is required.";

    /// <summary>A BR Code carries no more of the name (<c>ManualPix.ReceiverNameMaxLength</c>).</summary>
    public const string ReceiverNameTooLong = "Receiver's name must be at most 25 characters.";

    /// <summary>A BR Code carries no more of the city (<c>ManualPix.ReceiverCityMaxLength</c>).</summary>
    public const string ReceiverCityTooLong = "Receiver's city must be at most 15 characters.";
}

public static class ManualPixMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>(SellerAccessMessages.StatusCodes)
        {
            [ManualPixMessages.Retrieved] = HttpStatusCodes.Ok,
            [ManualPixMessages.TurnedOn] = HttpStatusCodes.Ok,
            [ManualPixMessages.TurnedOff] = HttpStatusCodes.Ok,
            [ManualPixMessages.PixKeyRequired] = HttpStatusCodes.BadRequest,
            [ManualPixMessages.PixKeyInvalid] = HttpStatusCodes.BadRequest,
            [ManualPixMessages.ReceiverNameRequired] = HttpStatusCodes.BadRequest,
            [ManualPixMessages.ReceiverNameTooLong] = HttpStatusCodes.BadRequest,
            [ManualPixMessages.ReceiverCityRequired] = HttpStatusCodes.BadRequest,
            [ManualPixMessages.ReceiverCityTooLong] = HttpStatusCodes.BadRequest
        });
}
