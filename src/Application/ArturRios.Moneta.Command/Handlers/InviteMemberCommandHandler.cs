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
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-04: an Owner of an active seller (AF-01, AF-08) invites an address to join it in a role. The address may be
///     neither a member nor hold an open invitation to the seller (AF-03). Heimdall is asked first, and nothing is
///     recorded unless it sent its registration invitation or found the address registered (AF-04, AF-05); Moneta's
///     email is then queued with the invitation, and a Hermes failure leaves both standing (AF-06).
/// </summary>
public class InviteMemberCommandHandler(
    IAsyncRepository<MemberInvitation, long> invitations,
    IAsyncReadOnlyRepository<Member, long> members,
    SellerAccess access,
    IHeimdallClient heimdall,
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

        // Step 5, FR-PL-02; AF-04 carries on, AF-05 records nothing.
        HeimdallInvitationResult heimdallResult;

        switch (await heimdall.SendRegistrationInvitationAsync(email, Invitation.Lifetime, cancellationToken))
        {
            case RegistrationInvitationOutcome.Sent:
                heimdallResult = HeimdallInvitationResult.Sent;
                break;
            case RegistrationInvitationOutcome.AlreadyRegistered:
                heimdallResult = HeimdallInvitationResult.AlreadyRegistered;
                break;
            case RegistrationInvitationOutcome.InvalidAddress:
                return output.WithError(MemberInvitationMessages.EmailInvalid);
            case RegistrationInvitationOutcome.Refused:
                return output.WithError(MemberInvitationMessages.HeimdallRefused);
            default:
                return output.WithError(MemberInvitationMessages.HeimdallUnavailable);
        }

        // Step 4: the single-use token; only its hash is kept.
        var token = InvitationTokens.New();
        var invitation = MemberInvitation.Create(seller, email, role, InvitationTokens.Hash(token), heimdallResult,
            command.ActingIdentityId, now);

        // Step 6, FR-PL-03: the email is saved with the invitation, then tried.
        invitation.OutgoingEmail = outbox.Queue(MemberInvitationEmail.Compose(email, seller.Name, role,
            links.Invitation(token), heimdallResult, invitation.ExpiresAt));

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
