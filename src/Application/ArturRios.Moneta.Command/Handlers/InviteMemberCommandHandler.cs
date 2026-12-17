using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Data.Relational.Core.Repositories;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Emails;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-04: an Owner of an active seller (AF-01, AF-08) invites an address to join it in a role. The address may be
///     neither a member nor hold an open invitation to the seller (AF-03). Heimdall is not asked (step 5): Moneta's
///     email, the only one, is queued with the invitation, and a Hermes failure leaves both standing (AF-06).
/// </summary>
public class InviteMemberCommandHandler(
    IAsyncRepository<MemberInvitation, long> invitations,
    IAsyncReadOnlyRepository<Member, long> members,
    SellerAccess access,
    IEmailOutbox outbox,
    IUiLinks links,
    IValidator<InviteMemberCommand> validator,
    TimeProvider clock) : ICommandHandlerAsync<InviteMemberCommand, MemberInvitationCommandOutput>
{
    public async Task<DataOutput<MemberInvitationCommandOutput?>> HandleAsync(InviteMemberCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<MemberInvitationCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageMembers, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        // AF-02.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var seller = allowed.Member!.Seller;
        var email = Invitation.Normalize(command.Email);
        InviteMemberCommandValidator.TryParse(command.Role!, out var role);
        var now = clock.GetUtcNow();

        // AF-03, FR-MB-02.
        if (await members.Query().AnyAsync(x => x.Seller.PublicId == seller.PublicId && x.Email == email,
                cancellationToken))
        {
            return output.WithError(MemberInvitationMessages.AlreadyMember);
        }

        // One open invitation per address and seller; one past its expiry is written expired, so the database's index
        // lets the new one in.
        var open = await invitations.Query()
            .Where(x => x.Seller.PublicId == seller.PublicId && x.Email == email && x.State == InvitationState.Open)
            .ToListAsync(cancellationToken);

        if (open.Any(invitation => invitation.StateAt(now) == InvitationState.Open))
        {
            return output.WithError(MemberInvitationMessages.OpenInvitationExists);
        }

        foreach (var stale in open)
        {
            stale.Expire(now);
            await invitations.UpdateAsync(stale, cancellationToken);
        }

        // Step 4: the single-use token; only its hash is kept.
        var token = InvitationTokens.New();
        var invitation = MemberInvitation.Create(seller, email, role, InvitationTokens.Hash(token),
            HeimdallInvitationResult.NotAsked, command.ActingIdentityId, now);

        // Step 6, FR-PL-03: the email is saved with the invitation, then tried.
        invitation.OutgoingEmail = outbox.Queue(MemberInvitationEmail.Compose(email, seller.Name, role,
            links.Invitation(token), invitation.ExpiresAt));

        var created = await invitations.CreateAsync(invitation, cancellationToken);

        if (!created.Success)
        {
            // Another request opened one for the address between the check and here.
            return created.Errors.Contains(RelationalErrors.UniqueViolationMessage)
                ? output.WithError(MemberInvitationMessages.OpenInvitationExists)
                : output.WithErrors(created.Errors);
        }

        await outbox.TrySendAsync(invitation.OutgoingEmail, cancellationToken);

        return output.WithData(MemberInvitationCommandOutput.From(invitation, now))
            .WithMessage(MemberInvitationMessages.Created);
    }
}
