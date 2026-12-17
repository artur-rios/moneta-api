using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Identity;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Outbound;
using ArturRios.Moneta.Shared.RateLimiting;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     <c>POST /api/invitations/{token}/account</c> (FR-AU-14; UC-02 and UC-05 step 2): the holder of an open invitation
///     creates their account in Moneta's scope, for the invitation's address, and is signed in. Moneta's single-use link
///     proves the address, as it does for accepting; Heimdall's code is asked for, with caller delivery, only now, and
///     spent at once, so it is never stored, logged or returned, and a second attempt gets a fresh one. The invitation
///     stays open: accepting it is the next step.
/// </summary>
public class CreateInvitationAccountCommandHandler(
    IAsyncReadOnlyRepository<SellerInvitation, long> sellerInvitations,
    IAsyncReadOnlyRepository<MemberInvitation, long> memberInvitations,
    IHeimdallClient heimdall,
    IHeimdallTokenReader reader,
    MemberProfiles profiles,
    IValidator<CreateInvitationAccountCommand> validator,
    ITargetRateLimiter limiter,
    TimeProvider clock) : ICommandHandlerAsync<CreateInvitationAccountCommand, SignInCommandOutput>
{
    /// <summary>
    ///     Each invitation's own budget of attempts (IR-10): every attempt asks Heimdall for a code, from Moneta's one
    ///     application budget there, so one link's holder must not spend it for every invitee.
    /// </summary>
    public const string RateLimitScope = "invitation-account";

    public async Task<DataOutput<SignInCommandOutput?>> HandleAsync(CreateInvitationAccountCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<SignInCommandOutput?>.New;

        // AF-01, AF-13: the link first, as reading it does.
        if (await AddressOfAsync(command.Token, cancellationToken) is not { } invited)
        {
            return output.WithError(InvitationMessages.NotFound);
        }

        if (invited.Unusable is { } unusable)
        {
            return output.WithError(unusable);
        }

        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        if (!limiter.TryAcquire(RateLimitScope, command.Token))
        {
            return output.WithError(InvitationAccountMessages.TooManyAttempts);
        }

        // AF-09, AF-12.
        var code = await heimdall.RequestInvitationCodeAsync(invited.Email, cancellationToken);

        switch (code.Outcome)
        {
            case InvitationCodeOutcome.Issued when code.Code is not null:
                break;
            case InvitationCodeOutcome.AlreadyRegistered:
                return output.WithError(InvitationAccountMessages.AlreadyHasAccount);
            case InvitationCodeOutcome.InvalidAddress:
                return output.WithError(InvitationAccountMessages.AddressNotAccepted);
            default:
                return output.WithError(InvitationMessages.HeimdallUnavailable);
        }

        var password = command.Password!;
        var registered = await heimdall.RegisterAsync(invited.Email, command.Name!.Trim(), password, code.Code,
            cancellationToken);

        if (RegistrationError(registered) is { } refused)
        {
            return refused.Count == 0
                ? output.WithError(InvitationMessages.HeimdallUnavailable)
                : output.WithErrors(refused);
        }

        // A new account in Moneta's scope: the sign-in is the scope's, and answers as POST /api/auth/sign-in does.
        var signedIn = await heimdall.SignInAsync(invited.Email, password, true, cancellationToken);

        return SignInRelay.ErrorOf(signedIn) is { } error
            ? output.WithError(error)
            : await SignInRelay.CompleteAsync(signedIn.Body?.Data, reader, profiles, cancellationToken);
    }

    /// <summary>
    ///     Null when Heimdall registered the address; otherwise what to answer: AF-09's 409, AF-11's, Heimdall's own field
    ///     errors (AF-10), or nothing for a Heimdall that cannot register anyone now (AF-12, a 503).
    /// </summary>
    private static IReadOnlyList<string>? RegistrationError(ServiceResult<HeimdallAnswer<object>> registered)
    {
        if (registered is { Failure: ServiceFailure.None, IsSuccessStatus: true })
        {
            return null;
        }

        var errors = registered.Body?.Errors ?? [];

        return registered switch
        {
            { Failure: not ServiceFailure.None } => [],
            { StatusCode: 409 } => [InvitationAccountMessages.AlreadyHasAccount],
            { StatusCode: 400 } when errors.Contains(HeimdallInvitationCodeInvalid) =>
                [InvitationAccountMessages.CodeNotAccepted],
            { StatusCode: 400 } when errors.Count > 0 => errors,
            _ => []
        };
    }

    /// <summary>Heimdall's answer to a code it does not accept, whatever the cause (its AF-68b).</summary>
    private const string HeimdallInvitationCodeInvalid = "This invitation code is not valid.";

    private async Task<InvitedAddress?> AddressOfAsync(string token, CancellationToken cancellationToken)
    {
        if (!InvitationTokens.IsWellFormed(token))
        {
            return null;
        }

        var hash = InvitationTokens.Hash(token);
        var now = clock.GetUtcNow();

        if (await sellerInvitations.Query().FirstOrDefaultAsync(x => x.TokenHash.SequenceEqual(hash),
                cancellationToken) is { } seller)
        {
            return new InvitedAddress(seller.Email, SellerInvitationMessages.UnusableBecause(seller.StateAt(now)));
        }

        return await memberInvitations.Query().FirstOrDefaultAsync(x => x.TokenHash.SequenceEqual(hash),
                cancellationToken) is { } member
            ? new InvitedAddress(member.Email, SellerInvitationMessages.UnusableBecause(member.StateAt(now)))
            : null;
    }

    private sealed record InvitedAddress(string Email, string? Unusable);
}
