using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-04, revoking: an Owner of an active seller revokes one of its open member invitations, whose link stops working
///     at once (FR-MB-04); one already used, revoked or expired is left as it is, and the answer says which (AF-07).
///     Another seller's invitation is answered as if it did not exist.
/// </summary>
public class RevokeMemberInvitationCommandHandler(
    IAsyncRepository<MemberInvitation, long> invitations,
    SellerAccess access,
    TimeProvider clock) : ICommandHandlerAsync<RevokeMemberInvitationCommand, MemberInvitationCommandOutput>
{
    public async Task<DataOutput<MemberInvitationCommandOutput?>> HandleAsync(RevokeMemberInvitationCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<MemberInvitationCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageMembers, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var invitation = await invitations.Query()
            .Include(x => x.OutgoingEmail)
            .FirstOrDefaultAsync(x => x.PublicId == command.InvitationId && x.Seller.PublicId == command.SellerId,
                cancellationToken);

        if (invitation is null)
        {
            return output.WithError(MemberInvitationMessages.NotFound);
        }

        var now = clock.GetUtcNow();

        switch (invitation.Revoke(now))
        {
            case InvitationState.Accepted:
                return output.WithError(MemberInvitationMessages.AlreadyAccepted);
            case InvitationState.Revoked:
                return output.WithError(MemberInvitationMessages.AlreadyRevoked);
            case InvitationState.Expired:
                return output.WithError(MemberInvitationMessages.AlreadyExpired);
        }

        var saved = await invitations.UpdateAsync(invitation, cancellationToken);

        return saved.Success
            ? output.WithData(MemberInvitationCommandOutput.From(invitation, now))
                .WithMessage(MemberInvitationMessages.Revoked)
            : output.WithErrors(saved.Errors);
    }
}
