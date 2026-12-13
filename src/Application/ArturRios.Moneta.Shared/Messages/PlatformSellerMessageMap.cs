using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

public static class PlatformSellerMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>
        {
            [PlatformSellerMessages.Retrieved] = HttpStatusCodes.Ok,
            [PlatformSellerMessages.Suspended] = HttpStatusCodes.Ok,
            [PlatformSellerMessages.Reactivated] = HttpStatusCodes.Ok,
            [PlatformSellerMessages.NotFound] = HttpStatusCodes.NotFound,
            [PlatformSellerMessages.AlreadySuspended] = HttpStatusCodes.Conflict,
            [PlatformSellerMessages.AlreadyActive] = HttpStatusCodes.Conflict,
            [PlatformSellerMessages.InvalidState] = HttpStatusCodes.BadRequest,
            [PaginationMessages.InvalidPageNumber] = HttpStatusCodes.BadRequest,
            [PaginationMessages.InvalidPageSize] = HttpStatusCodes.BadRequest
        });
}
