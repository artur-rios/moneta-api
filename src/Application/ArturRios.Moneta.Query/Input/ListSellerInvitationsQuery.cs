using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary><c>GET /api/platform/seller-invitations</c> (FR-PL-05): the seller invitations, newest first.</summary>
public class ListSellerInvitationsQuery : BaseQuery
{
    /// <summary>Only those in this state: Open, Accepted, Revoked or Expired (any case).</summary>
    public string? State { get; set; }
}
