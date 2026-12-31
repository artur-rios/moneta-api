using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>
///     UC-24 step 6 (FR-CK-20): the manual Pix payments of the seller that are still Pending, each with what a member
///     needs to find the money in the seller's bank account. Every member reads them, a suspended seller's too; only
///     an Owner or Admin of an active seller confirms or rejects one. A payment stays listed after its checkout
///     expired or was canceled, and after manual Pix was turned off (UC-11 AF-03), until a member answers it.
/// </summary>
public class ManualPixPaymentsQueryHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<Payment, long> payments,
    IAsyncReadOnlyRepository<Checkout, long> checkouts)
    : IQueryHandlerAsync<ManualPixPaymentsQuery, ManualPixPaymentsQueryOutput>
{
    public const int Limit = 200;

    public async Task<DataOutput<ManualPixPaymentsQueryOutput?>> HandleAsync(ManualPixPaymentsQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ManualPixPaymentsQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var sellerId = query.SellerId;
        var found = await payments.Query().AsNoTracking()
            .Include(x => x.Bill).ThenInclude(x => x.Customer)
            .Include(x => x.Refunds)
            .Where(x => x.Method == PaymentKind.ManualPix && x.State == PaymentState.Pending &&
                        x.Bill.Seller.PublicId == sellerId)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Take(Limit + 1)
            .ToListAsync(cancellationToken);
        var shown = found.Take(Limit).ToList();

        // Each payment's checkout is the one its bill was written for.
        var billIds = shown.Select(x => x.Bill.PublicId).ToList();
        var paid = await checkouts.Query().AsNoTracking()
            .Include(x => x.Price).ThenInclude(x => x.Product)
            .Include(x => x.Bill)
            .Where(x => x.Bill != null && billIds.Contains(x.Bill.PublicId))
            .ToListAsync(cancellationToken);
        var byBill = paid.ToDictionary(x => x.Bill!.PublicId);

        return output.WithData(new ManualPixPaymentsQueryOutput
        {
            Payments = [.. shown.Select(x => ManualPixPaymentView.From(x, byBill.GetValueOrDefault(x.Bill.PublicId)))],
            More = found.Count > Limit
        }).WithMessage(ManualPixPaymentMessages.Retrieved);
    }
}
