using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

public static class SellerInvitationMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>
        {
            [SellerInvitationMessages.Created] = HttpStatusCodes.Created,
            [SellerInvitationMessages.Retrieved] = HttpStatusCodes.Ok,
            [SellerInvitationMessages.Revoked] = HttpStatusCodes.Ok,
            [SellerInvitationMessages.EmailRequired] = HttpStatusCodes.BadRequest,
            [SellerInvitationMessages.EmailInvalid] = HttpStatusCodes.BadRequest,
            [SellerInvitationMessages.InvalidState] = HttpStatusCodes.BadRequest,
            [SellerInvitationMessages.OpenInvitationExists] = HttpStatusCodes.Conflict,
            [SellerInvitationMessages.NotFound] = HttpStatusCodes.NotFound,
            [SellerInvitationMessages.AlreadyAccepted] = HttpStatusCodes.Conflict,
            [SellerInvitationMessages.AlreadyRevoked] = HttpStatusCodes.Conflict,
            [SellerInvitationMessages.AlreadyExpired] = HttpStatusCodes.Conflict,
            [SellerInvitationMessages.HeimdallUnavailable] = HttpStatusCodes.ServiceUnavailable,
            [SellerInvitationMessages.HeimdallRefused] = HttpStatusCodes.ServiceUnavailable,
            [PaginationMessages.InvalidPageNumber] = HttpStatusCodes.BadRequest,
            [PaginationMessages.InvalidPageSize] = HttpStatusCodes.BadRequest
        });
}
