using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-01, revoking: an open seller invitation's link stops working at once (FR-PL-05); one already used, revoked or
///     expired is left as it is, and the answer says which (AF-08).
/// </summary>
public class RevokeSellerInvitationCommandHandler(
    IAsyncRepository<SellerInvitation, long> invitations,
    TimeProvider clock) : ICommandHandlerAsync<RevokeSellerInvitationCommand, SellerInvitationCommandOutput>
{
    public async Task<DataOutput<SellerInvitationCommandOutput?>> HandleAsync(RevokeSellerInvitationCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<SellerInvitationCommandOutput?>.New;

        var invitation = await invitations.Query()
            .Include(x => x.OutgoingEmail)
            .FirstOrDefaultAsync(x => x.PublicId == command.InvitationId, cancellationToken);

        if (invitation is null)
        {
            return output.WithError(SellerInvitationMessages.NotFound);
        }

        var now = clock.GetUtcNow();

        switch (invitation.Revoke(now))
        {
            case InvitationState.Accepted:
                return output.WithError(SellerInvitationMessages.AlreadyAccepted);
            case InvitationState.Revoked:
                return output.WithError(SellerInvitationMessages.AlreadyRevoked);
            case InvitationState.Expired:
                return output.WithError(SellerInvitationMessages.AlreadyExpired);
        }

        var saved = await invitations.UpdateAsync(invitation, cancellationToken);

        return saved.Success
            ? output.WithData(SellerInvitationCommandOutput.From(invitation, now))
                .WithMessage(SellerInvitationMessages.Revoked)
            : output.WithErrors(saved.Errors);
    }
}
