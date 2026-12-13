using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-02 steps 3 to 6: a signed-in person accepts the seller invitation sent to their Heimdall email, which creates
///     the seller, active and with nothing of its own (FR-PL-06, FR-PL-09), with them as its first Owner (FR-PL-07).
/// </summary>
public class AcceptSellerInvitationCommandHandler(
    IAsyncRepository<SellerInvitation, long> invitations,
    IHeimdallClient heimdall,
    ISellerInvitationAcceptance acceptance,
    IValidator<AcceptSellerInvitationCommand> validator,
    AcceptMemberInvitation memberInvitations,
    TimeProvider clock) : ICommandHandlerAsync<AcceptSellerInvitationCommand, SellerMembershipCommandOutput>
{
    public async Task<DataOutput<SellerMembershipCommandOutput?>> HandleAsync(AcceptSellerInvitationCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<SellerMembershipCommandOutput?>.New;
        var now = clock.GetUtcNow();

        // AF-01, AF-02: the link first, so a dead one says so whatever the form holds.
        var invitation = await FindAsync(command.Token, cancellationToken);

        if (invitation is null)
        {
            // UC-05: the same link joins a seller when the token is a member invitation's.
            return await memberInvitations.HandleAsync(command, cancellationToken);
        }

        if (SellerInvitationMessages.UnusableBecause(invitation.StateAt(now)) is { } unusable)
        {
            return output.WithError(unusable);
        }

        // AF-05.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        // Step 4, FR-PL-08: Heimdall's tokens carry no email, so the person's own record is read with their token.
        var person = await heimdall.GetPersonAsync(command.ActingIdentityId, command.AccessToken, cancellationToken);

        if (!person.IsSuccessStatus || person.Body?.Data is not { Email: { } email } profile)
        {
            return output.WithError(InvitationMessages.HeimdallUnavailable);
        }

        if (SellerInvitation.Normalize(email) != invitation.Email)
        {
            return output.WithError(InvitationMessages.OtherAddress);
        }

        // Steps 5 and 6, as one write that only an open invitation lets through (AF-06).
        var seller = Seller.Create(command.Name!, command.Country!, now);
        var owner = Member.Create(seller, command.ActingIdentityId, profile.Name, email, MemberRole.Owner, now);

        if (!await acceptance.TryAcceptAsync(invitation, seller, now, cancellationToken))
        {
            return output.WithError(SellerInvitationMessages.AlreadyAccepted);
        }

        return output.WithData(SellerMembershipCommandOutput.From(owner)).WithMessage(InvitationMessages.SellerCreated);
    }

    private async Task<SellerInvitation?> FindAsync(string token, CancellationToken cancellationToken)
    {
        if (!InvitationTokens.IsWellFormed(token))
        {
            return null;
        }

        var hash = InvitationTokens.Hash(token);

        return await invitations.Query().FirstOrDefaultAsync(x => x.TokenHash.SequenceEqual(hash), cancellationToken);
    }
}
