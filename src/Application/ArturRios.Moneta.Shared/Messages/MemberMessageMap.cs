using ArturRios.Util.Http;

namespace ArturRios.Moneta.Shared.Messages;

/// <summary>Members and member invitations (UC-04), with the seller-access answers every seller-area request can give.</summary>
public static class MemberMessageMap
{
    public static readonly IReadOnlyDictionary<string, int> StatusCodes = DataAccessMessageMap.CombinedWith(
        new Dictionary<string, int>(SellerAccessMessages.StatusCodes)
        {
            [MemberMessages.Retrieved] = HttpStatusCodes.Ok,
            [MemberMessages.RoleChanged] = HttpStatusCodes.Ok,
            [MemberMessages.Removed] = HttpStatusCodes.Ok,
            [MemberMessages.Left] = HttpStatusCodes.Ok,
            [MemberMessages.NotFound] = HttpStatusCodes.NotFound,
            [MemberMessages.LastOwner] = HttpStatusCodes.Conflict,
            [MemberInvitationMessages.Created] = HttpStatusCodes.Created,
            [MemberInvitationMessages.Revoked] = HttpStatusCodes.Ok,
            [MemberInvitationMessages.EmailRequired] = HttpStatusCodes.BadRequest,
            [MemberInvitationMessages.EmailInvalid] = HttpStatusCodes.BadRequest,
            [MemberInvitationMessages.RoleRequired] = HttpStatusCodes.BadRequest,
            [MemberInvitationMessages.RoleInvalid] = HttpStatusCodes.BadRequest,
            [MemberInvitationMessages.AlreadyMember] = HttpStatusCodes.Conflict,
            [MemberInvitationMessages.OpenInvitationExists] = HttpStatusCodes.Conflict,
            [MemberInvitationMessages.NotFound] = HttpStatusCodes.NotFound,
            [MemberInvitationMessages.AlreadyAccepted] = HttpStatusCodes.Conflict,
            [MemberInvitationMessages.AlreadyRevoked] = HttpStatusCodes.Conflict,
            [MemberInvitationMessages.AlreadyExpired] = HttpStatusCodes.Conflict,
            [MemberInvitationMessages.HeimdallUnavailable] = HttpStatusCodes.ServiceUnavailable,
            [MemberInvitationMessages.HeimdallRefused] = HttpStatusCodes.ServiceUnavailable
        });
}
