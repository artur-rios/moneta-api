using System.Linq.Expressions;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Query.Validation;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using FluentValidation;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>
///     UC-01 step 2, FR-PL-05: the seller invitations, newest first, each in its state as of the request (an open one
///     past its expiry reads as expired), and whether Moneta's email for it has gone (AF-07).
/// </summary>
public class ListSellerInvitationsQueryHandler(
    IAsyncReadOnlyRepository<SellerInvitation, long> invitations,
    IValidator<ListSellerInvitationsQuery> validator,
    TimeProvider clock) : IPaginatedQueryHandlerAsync<ListSellerInvitationsQuery, SellerInvitationQueryOutput>
{
    public async Task<PaginatedOutput<SellerInvitationQueryOutput>> HandleAsync(ListSellerInvitationsQuery query,
        CancellationToken cancellationToken = default)
    {
        var validation = await validator.ValidateAsync(query, cancellationToken);

        if (!validation.IsValid)
        {
            return PaginatedOutput<SellerInvitationQueryOutput>.New
                .WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        // One reading of the clock for every row, so "expired" means the same across a page.
        var now = clock.GetUtcNow();
        var rows = invitations.Query();

        if (query.State is { } state && ListSellerInvitationsQueryValidator.TryParse(state, out var wanted))
        {
            rows = rows.Where(InState(wanted, now));
        }

        var page = await rows
            .OrderByDescending(x => x.CreatedAt)
            .ThenByDescending(x => x.Id)
            .Select(x => new SellerInvitationQueryOutput
            {
                Id = x.PublicId,
                Email = x.Email,
                State = x.State == InvitationState.Open && x.ExpiresAt <= now ? InvitationState.Expired : x.State,
                HeimdallResult = x.HeimdallResult,
                EmailState = x.OutgoingEmail != null ? x.OutgoingEmail.State : null,
                CreatedAt = x.CreatedAt,
                ExpiresAt = x.ExpiresAt,
                AcceptedAt = x.AcceptedAt,
                RevokedAt = x.RevokedAt
            })
            .PaginateAsync(query.PageNumber, query.PageSize, cancellationToken: cancellationToken);

        return page.WithMessage(SellerInvitationMessages.Retrieved);
    }

    /// <summary><see cref="SellerInvitation.StateAt" />, written as a filter the database runs.</summary>
    private static Expression<Func<SellerInvitation, bool>> InState(InvitationState state, DateTimeOffset now) =>
        state switch
        {
            InvitationState.Open => x => x.State == InvitationState.Open && x.ExpiresAt > now,
            InvitationState.Expired => x =>
                x.State == InvitationState.Expired || (x.State == InvitationState.Open && x.ExpiresAt <= now),
            _ => x => x.State == state
        };
}
