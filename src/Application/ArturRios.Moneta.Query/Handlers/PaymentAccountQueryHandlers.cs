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
///     Any member reads the seller's active payment accounts (UC-08 AF-07): what each serves, its notification address
///     (FR-PA-06), and at most the last four characters of each secret (FR-PA-05).
/// </summary>
public class ListPaymentAccountsQueryHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<PaymentAccount, long> accounts,
    IPaymentGatewayCatalog catalog,
    IPaymentNotificationAddresses addresses) : IQueryHandlerAsync<ListPaymentAccountsQuery, PaymentAccountsQueryOutput>
{
    public async Task<DataOutput<PaymentAccountsQueryOutput?>> HandleAsync(ListPaymentAccountsQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<PaymentAccountsQueryOutput?>.New;

        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var connected = await accounts.Query()
            .Where(x => x.Seller.PublicId == query.SellerId && x.State == PaymentAccountState.Active)
            .OrderBy(x => x.ConnectedAt)
            .ToListAsync(cancellationToken);

        return output.WithData(new PaymentAccountsQueryOutput
        {
            Accounts = [.. connected.Select(account => PaymentAccountView.From(account, catalog, addresses))]
        }).WithMessage(PaymentAccountMessages.Retrieved);
    }
}

/// <summary>The companies whose gateway packages are registered, and the credentials each asks for (UC-08 step 2).</summary>
public class ListPaymentCompaniesQueryHandler(IPaymentGatewayCatalog catalog)
    : IQueryHandlerAsync<ListPaymentCompaniesQuery, PaymentCompaniesQueryOutput>
{
    public Task<DataOutput<PaymentCompaniesQueryOutput?>> HandleAsync(ListPaymentCompaniesQuery query,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(DataOutput<PaymentCompaniesQueryOutput?>.New.WithData(new PaymentCompaniesQueryOutput
        {
            Companies =
            [
                .. catalog.Companies.Select(company => new PaymentCompanyQueryOutput
                {
                    Company = company,
                    Fields =
                    [
                        .. catalog.Find(company)!.CredentialFields.Select(field => new PaymentCredentialFieldQueryOutput
                        {
                            Name = field.Name,
                            Label = field.Label,
                            Secret = field.IsSecret
                        })
                    ]
                })
            ]
        }).WithMessage(PaymentAccountMessages.CompaniesRetrieved));
}

/// <summary>
///     Any member reads the seller's payment orders (UC-09 step 1, AF-01): each order the release keeps, its active
///     accounts first to last.
/// </summary>
public class ListPaymentOrdersQueryHandler(SellerAccess access, IAsyncReadOnlyRepository<PaymentOrderEntry, long> entries)
    : IQueryHandlerAsync<ListPaymentOrdersQuery, PaymentOrdersQueryOutput>
{
    public async Task<DataOutput<PaymentOrdersQueryOutput?>> HandleAsync(ListPaymentOrdersQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<PaymentOrdersQueryOutput?>.New;

        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var found = await entries.Query()
            .Include(x => x.PaymentAccount)
            .Where(x => x.PaymentAccount.Seller.PublicId == query.SellerId)
            .ToListAsync(cancellationToken);

        return output.WithData(new PaymentOrdersQueryOutput { Orders = PaymentOrderView.From(found) })
            .WithMessage(PaymentOrderMessages.Retrieved);
    }
}
