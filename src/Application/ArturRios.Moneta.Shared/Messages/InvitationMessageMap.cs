using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

public static class InvitationMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>
        {
            [InvitationMessages.Retrieved] = HttpStatusCodes.Ok,
            [InvitationMessages.SellerCreated] = HttpStatusCodes.Created,
            [InvitationMessages.SellerJoined] = HttpStatusCodes.Created,
            [InvitationMessages.AlreadyMember] = HttpStatusCodes.Conflict,
            [InvitationMessages.NotFound] = HttpStatusCodes.NotFound,
            [SellerInvitationMessages.AlreadyAccepted] = HttpStatusCodes.Conflict,
            [SellerInvitationMessages.AlreadyRevoked] = HttpStatusCodes.Conflict,
            [SellerInvitationMessages.AlreadyExpired] = HttpStatusCodes.Conflict,
            [InvitationMessages.OtherAddress] = HttpStatusCodes.Forbidden,
            [InvitationMessages.NameRequired] = HttpStatusCodes.BadRequest,
            [InvitationMessages.NameTooLong] = HttpStatusCodes.BadRequest,
            [InvitationMessages.CountryRequired] = HttpStatusCodes.BadRequest,
            [InvitationMessages.CountryUnknown] = HttpStatusCodes.BadRequest,
            [InvitationMessages.HeimdallUnavailable] = HttpStatusCodes.ServiceUnavailable
        });
}
