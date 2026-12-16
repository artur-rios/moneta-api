using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Disputes;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>
///     UC-35 step 5 (FR-RF-13): the seller's disputes, the open ones first since they await an answer, then the newest,
///     each with the link to answer it at the company. Every member may see them.
/// </summary>
public class DisputesQueryHandler(SellerAccess access, IAsyncReadOnlyRepository<Dispute, long> disputes)
    : IQueryHandlerAsync<DisputesQuery, DisputesQueryOutput>
{
    /// <summary>The most disputes listed at once.</summary>
    public const int Limit = 200;

    public async Task<DataOutput<DisputesQueryOutput?>> HandleAsync(DisputesQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<DisputesQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var sellerId = query.SellerId;
        var found = await disputes.Query().AsNoTracking()
            .Where(x => x.Payment.Bill.Seller.PublicId == sellerId)
            .OrderBy(x => x.State == DisputeState.Open ? 0 : 1).ThenByDescending(x => x.OpenedAt)
            .ThenByDescending(x => x.Id)
            .Take(Limit + 1)
            .Select(x => new SellerDisputeView(x.PublicId, x.Payment.PublicId, x.Payment.Bill.PublicId,
                x.Payment.Bill.Customer.Email, x.Payment.Bill.Customer.Name, x.Amount, x.Payment.Bill.Currency,
                x.Reason, x.AnswerBy, x.State, x.CompanyUrl, x.OpenedAt, x.ClosedAt))
            .ToListAsync(cancellationToken);

        return output.WithData(new DisputesQueryOutput { Disputes = [.. found.Take(Limit)], More = found.Count > Limit })
            .WithMessage(DisputeMessages.Retrieved);
    }
}
