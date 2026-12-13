using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/invitations/{token}</c> (UC-02 step 1): what an invitation link invites to.</summary>
public class GetInvitationQuery : BaseQuery
{
    public string Token { get; set; } = string.Empty;
}
