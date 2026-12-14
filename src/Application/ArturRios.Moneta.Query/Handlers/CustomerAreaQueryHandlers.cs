using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>
///     UC-39 step 1 (FR-CA-04): the session's customer reads their subscriptions, newest first, whatever their state,
///     and no one else's (FR-AU-12).
/// </summary>
public class ListCustomerSubscriptionsQueryHandler(IAsyncReadOnlyRepository<Subscription, long> subscriptions)
    : IQueryHandlerAsync<ListCustomerSubscriptionsQuery, CustomerSubscriptionsQueryOutput>
{
    public async Task<DataOutput<CustomerSubscriptionsQueryOutput?>> HandleAsync(ListCustomerSubscriptionsQuery query,
        CancellationToken cancellationToken = default)
    {
        var found = await subscriptions.Query().AsNoTracking()
            .Include(x => x.Price).ThenInclude(x => x.Product)
            .Include(x => x.ScheduledPrice).ThenInclude(x => x!.Product)
            .Include(x => x.Coupon)
            .Include(x => x.DefaultMethod)
            .Include(x => x.BackupMethod)
            .Where(x => x.Customer.PublicId == query.CustomerId)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);

        return DataOutput<CustomerSubscriptionsQueryOutput?>.New
            .WithData(new CustomerSubscriptionsQueryOutput
            {
                Subscriptions = [.. found.Select(CustomerSubscriptionView.From)]
            })
            .WithMessage(CustomerAreaMessages.SubscriptionsRetrieved);
    }
}

/// <summary>
///     UC-39 step 2 (FR-CA-05): the session's customer reads their bills, the latest due first, each with its lines and
///     its payments, oldest first (FR-AU-12).
/// </summary>
public class ListCustomerBillsQueryHandler(
    IAsyncReadOnlyRepository<Bill, long> bills,
    IAsyncReadOnlyRepository<Payment, long> payments)
    : IQueryHandlerAsync<ListCustomerBillsQuery, CustomerBillsQueryOutput>
{
    public async Task<DataOutput<CustomerBillsQueryOutput?>> HandleAsync(ListCustomerBillsQuery query,
        CancellationToken cancellationToken = default)
    {
        var found = await bills.Query().AsNoTracking()
            .Include(x => x.Subscription)
            .Include(x => x.Lines)
            .Where(x => x.Customer.PublicId == query.CustomerId)
            .OrderByDescending(x => x.DueAt).ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);

        var paid = (await payments.Query().AsNoTracking()
                .Include(x => x.Bill)
                .Include(x => x.PaymentMethod)
                .Where(x => x.Bill.Customer.PublicId == query.CustomerId)
                .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
                .ToListAsync(cancellationToken))
            .ToLookup(x => x.Bill.PublicId);

        return DataOutput<CustomerBillsQueryOutput?>.New
            .WithData(new CustomerBillsQueryOutput
            {
                Bills = [.. found.Select(bill => CustomerBillView.From(bill, paid[bill.PublicId]))]
            })
            .WithMessage(CustomerAreaMessages.BillsRetrieved);
    }
}

/// <summary>UC-39 step 3: the session's customer reads their billing details.</summary>
public class GetCustomerDetailsQueryHandler(IAsyncReadOnlyRepository<Customer, long> customers)
    : IQueryHandlerAsync<GetCustomerDetailsQuery, CustomerDetailsQueryOutput>
{
    public async Task<DataOutput<CustomerDetailsQueryOutput?>> HandleAsync(GetCustomerDetailsQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CustomerDetailsQueryOutput?>.New;
        var customer = await customers.Query().AsNoTracking()
            .FirstOrDefaultAsync(x => x.PublicId == query.CustomerId && x.DeletedAt == null, cancellationToken);

        return customer is null
            ? output.WithError(CustomerAreaMessages.CustomerNotFound)
            : output.WithData(new CustomerDetailsQueryOutput { Details = CustomerDetailsView.From(customer) })
                .WithMessage(CustomerAreaMessages.DetailsRetrieved);
    }
}
