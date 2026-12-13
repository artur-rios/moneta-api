using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>
///     UC-04 step 1, FR-MB-03: any member of the seller reads its members, by name, and its member invitations that are
///     still open, newest first.
/// </summary>
public class ListMembersQueryHandler(
    IAsyncReadOnlyRepository<Member, long> members,
    IAsyncReadOnlyRepository<MemberInvitation, long> invitations,
    SellerAccess access,
    TimeProvider clock) : IQueryHandlerAsync<ListMembersQuery, MembersQueryOutput>
{
    public async Task<DataOutput<MembersQueryOutput?>> HandleAsync(ListMembersQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<MembersQueryOutput?>.New;

        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var now = clock.GetUtcNow();

        var team = await members.Query()
            .Where(x => x.Seller.PublicId == query.SellerId)
            .OrderBy(x => x.Name ?? x.Email)
            .ThenBy(x => x.Email)
            .Select(x => new MemberQueryOutput
            {
                Id = x.PublicId,
                IdentityId = x.HeimdallIdentityId,
                Name = x.Name,
                Email = x.Email,
                Role = x.Role,
                JoinedAt = x.JoinedAt
            })
            .ToListAsync(cancellationToken);

        var open = await invitations.Query()
            .Where(x => x.Seller.PublicId == query.SellerId && x.State == InvitationState.Open && x.ExpiresAt > now)
            .OrderByDescending(x => x.CreatedAt)
            .Select(x => new MemberInvitationQueryOutput
            {
                Id = x.PublicId,
                Email = x.Email,
                Role = x.Role,
                HeimdallResult = x.HeimdallResult,
                EmailState = x.OutgoingEmail != null ? x.OutgoingEmail.State : null,
                CreatedAt = x.CreatedAt,
                ExpiresAt = x.ExpiresAt
            })
            .ToListAsync(cancellationToken);

        return output.WithData(new MembersQueryOutput { Members = team, Invitations = open })
            .WithMessage(MemberMessages.Retrieved);
    }
}
