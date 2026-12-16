using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>
///     UC-02 step 1: the invitation an opened link holds, to anyone holding the link. 404 for a token no invitation has
///     (AF-01), 409 saying which for one that was used, revoked or expired (AF-02).
/// </summary>
public class GetInvitationQueryHandler(
    IAsyncReadOnlyRepository<SellerInvitation, long> invitations,
    IAsyncReadOnlyRepository<MemberInvitation, long> memberInvitations,
    TimeProvider clock) : IQueryHandlerAsync<GetInvitationQuery, InvitationQueryOutput>
{
    public async Task<DataOutput<InvitationQueryOutput?>> HandleAsync(GetInvitationQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<InvitationQueryOutput?>.New;

        if (!InvitationTokens.IsWellFormed(query.Token))
        {
            return output.WithError(InvitationMessages.NotFound);
        }

        var hash = InvitationTokens.Hash(query.Token);
        var invitation = await invitations.Query()
            .FirstOrDefaultAsync(x => x.TokenHash.SequenceEqual(hash), cancellationToken);

        if (invitation is null)
        {
            return await MemberInvitationAsync(hash, output, cancellationToken);
        }

        if (SellerInvitationMessages.UnusableBecause(invitation.StateAt(clock.GetUtcNow())) is { } unusable)
        {
            return output.WithError(unusable);
        }

        return output.WithData(new InvitationQueryOutput
        {
            Kind = InvitationKind.Seller,
            Email = invitation.Email,
            ExpiresAt = invitation.ExpiresAt
        }).WithMessage(InvitationMessages.Retrieved);
    }

    /// <summary>UC-05 step 1: a member invitation's link names the seller and the role offered.</summary>
    private async Task<DataOutput<InvitationQueryOutput?>> MemberInvitationAsync(byte[] hash,
        DataOutput<InvitationQueryOutput?> output, CancellationToken cancellationToken)
    {
        var invitation = await memberInvitations.Query()
            .Include(x => x.Seller)
            .FirstOrDefaultAsync(x => x.TokenHash.SequenceEqual(hash), cancellationToken);

        if (invitation is null)
        {
            return output.WithError(InvitationMessages.NotFound);
        }

        if (SellerInvitationMessages.UnusableBecause(invitation.StateAt(clock.GetUtcNow())) is { } unusable)
        {
            return output.WithError(unusable);
        }

        return output.WithData(new InvitationQueryOutput
        {
            Kind = InvitationKind.Member,
            Email = invitation.Email,
            ExpiresAt = invitation.ExpiresAt,
            SellerName = invitation.Seller.Name,
            Role = invitation.Role
        }).WithMessage(InvitationMessages.Retrieved);
    }

}
