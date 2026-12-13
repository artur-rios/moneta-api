using System.Security.Cryptography;
using System.Text;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Data.Relational.Core.Repositories;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Emails;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-01: the platform admin invites an address to create a seller. Heimdall is asked first, and nothing is recorded
///     unless it sent its registration invitation or found the address registered (AF-06); Moneta's own email is then
///     queued with the invitation, and a Hermes failure leaves both standing (AF-07).
/// </summary>
public class InviteSellerCommandHandler(
    IAsyncRepository<SellerInvitation, long> invitations,
    IHeimdallClient heimdall,
    IEmailOutbox outbox,
    IUiLinks links,
    IValidator<InviteSellerCommand> validator,
    TimeProvider clock) : ICommandHandlerAsync<InviteSellerCommand, SellerInvitationCommandOutput>
{
    /// <summary>The link's token: 32 random bytes, which base64url writes in 43 characters.</summary>
    public const int TokenBytes = 32;

    public async Task<DataOutput<SellerInvitationCommandOutput?>> HandleAsync(InviteSellerCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<SellerInvitationCommandOutput?>.New;

        // AF-03.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var email = SellerInvitation.Normalize(command.Email);
        var now = clock.GetUtcNow();

        // AF-04, FR-PL-04: one open invitation per address. One past its expiry is written expired, so the
        // database's one-open-per-address index lets the new one in.
        var open = await invitations.Query()
            .Where(invitation => invitation.Email == email && invitation.State == InvitationState.Open)
            .ToListAsync(cancellationToken);

        if (open.Any(invitation => invitation.StateAt(now) == InvitationState.Open))
        {
            return output.WithError(SellerInvitationMessages.OpenInvitationExists);
        }

        foreach (var stale in open)
        {
            stale.Expire(now);
            await invitations.UpdateAsync(stale, cancellationToken);
        }

        // Step 6, FR-PL-02; AF-05 carries on, AF-06 records nothing.
        var result = await heimdall.SendRegistrationInvitationAsync(email, SellerInvitation.Lifetime, cancellationToken);

        HeimdallInvitationResult heimdallResult;

        switch (result)
        {
            case RegistrationInvitationOutcome.Sent:
                heimdallResult = HeimdallInvitationResult.Sent;
                break;
            case RegistrationInvitationOutcome.AlreadyRegistered:
                heimdallResult = HeimdallInvitationResult.AlreadyRegistered;
                break;
            case RegistrationInvitationOutcome.InvalidAddress:
                return output.WithError(SellerInvitationMessages.EmailInvalid);
            case RegistrationInvitationOutcome.Refused:
                return output.WithError(SellerInvitationMessages.HeimdallRefused);
            default:
                return output.WithError(SellerInvitationMessages.HeimdallUnavailable);
        }

        // Step 5: the single-use token; only its hash is kept.
        var token = Base64UrlEncode(RandomNumberGenerator.GetBytes(TokenBytes));
        var invitation = SellerInvitation.Create(email, HashToken(token), heimdallResult, command.ActingIdentityId, now);

        // Step 7, FR-PL-03: the email is saved with the invitation, then tried.
        invitation.OutgoingEmail = outbox.Queue(
            SellerInvitationEmail.Compose(email, links.Invitation(token), heimdallResult, invitation.ExpiresAt));

        var created = await invitations.CreateAsync(invitation, cancellationToken);

        if (!created.Success)
        {
            // Another request opened one for the address between the check and here.
            return created.Errors.Contains(RelationalErrors.UniqueViolationMessage)
                ? output.WithError(SellerInvitationMessages.OpenInvitationExists)
                : output.WithErrors(created.Errors);
        }

        await outbox.TrySendAsync(invitation.OutgoingEmail, cancellationToken);

        return output.WithData(SellerInvitationCommandOutput.From(invitation, now))
            .WithMessage(SellerInvitationMessages.Created);
    }

    /// <summary>How an invitation's token is kept, and looked up when its link is opened.</summary>
    public static byte[] HashToken(string token) => SHA256.HashData(Encoding.ASCII.GetBytes(token));

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
