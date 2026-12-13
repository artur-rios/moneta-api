using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-05 steps 3 to 5: a signed-in person accepts the member invitation sent to their Heimdall email and joins its
///     seller in its role (FR-MB-05), even a suspended one (AF-06). The link is the same as a seller invitation's, so
///     <see cref="AcceptSellerInvitationCommandHandler" /> hands over a token no seller invitation has; the name and
///     country a seller invitation asks for are not read.
/// </summary>
public class AcceptMemberInvitation(
    IAsyncRepository<MemberInvitation, long> invitations,
    IHeimdallClient heimdall,
    IMemberInvitationAcceptance acceptance,
    TimeProvider clock)
{
    public async Task<DataOutput<SellerMembershipCommandOutput?>> HandleAsync(AcceptSellerInvitationCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<SellerMembershipCommandOutput?>.New;
        var now = clock.GetUtcNow();

        var invitation = await FindAsync(command.Token, cancellationToken);

        // AF-01.
        if (invitation is null)
        {
            return output.WithError(InvitationMessages.NotFound);
        }

        // AF-02.
        if (SellerInvitationMessages.UnusableBecause(invitation.StateAt(now)) is { } unusable)
        {
            return output.WithError(unusable);
        }

        // Step 4, FR-PL-08, and AF-03: Heimdall's tokens carry no email, so the person's record is read with their token.
        var person = await heimdall.GetPersonAsync(command.ActingIdentityId, command.AccessToken, cancellationToken);

        if (!person.IsSuccessStatus || person.Body?.Data is not { Email: { } email } profile)
        {
            return output.WithError(InvitationMessages.HeimdallUnavailable);
        }

        if (Invitation.Normalize(email) != invitation.Email)
        {
            return output.WithError(InvitationMessages.OtherAddress);
        }

        var seller = invitation.Seller;

        // One membership per person and seller, whatever address they were a member under.
        if (seller.Members.Any(x => x.HeimdallIdentityId == command.ActingIdentityId))
        {
            return output.WithError(InvitationMessages.AlreadyMember);
        }

        // Step 5, as one write that only an open invitation lets through (AF-05).
        var member = Member.Create(seller, command.ActingIdentityId, profile.Name, email, invitation.Role, now);

        if (!await acceptance.TryAcceptAsync(invitation, member, now, cancellationToken))
        {
            seller.Members.Remove(member);

            return output.WithError(MemberInvitationMessages.AlreadyAccepted);
        }

        return output.WithData(SellerMembershipCommandOutput.From(member)).WithMessage(InvitationMessages.SellerJoined);
    }

    private async Task<MemberInvitation?> FindAsync(string token, CancellationToken cancellationToken)
    {
        if (!InvitationTokens.IsWellFormed(token))
        {
            return null;
        }

        var hash = InvitationTokens.Hash(token);

        return await invitations.Query()
            .Include(x => x.Seller).ThenInclude(x => x.Members)
            .FirstOrDefaultAsync(x => x.TokenHash.SequenceEqual(hash), cancellationToken);
    }
}
