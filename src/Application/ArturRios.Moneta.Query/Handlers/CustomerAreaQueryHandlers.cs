using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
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
            .Include(x => x.Receipt)
            .Where(x => x.Customer.PublicId == query.CustomerId)
            .OrderByDescending(x => x.DueAt).ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);

        var paid = (await payments.Query().AsNoTracking()
                .Include(x => x.Bill)
                .Include(x => x.PaymentMethod)
                .Include(x => x.Refunds)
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

/// <summary>UC-36 step 2: the session's customer reads one of their receipts (FR-CA-05).</summary>
public class GetCustomerReceiptQueryHandler(IAsyncReadOnlyRepository<Receipt, long> receipts)
    : IQueryHandlerAsync<GetCustomerReceiptQuery, CustomerReceiptQueryOutput>
{
    public async Task<DataOutput<CustomerReceiptQueryOutput?>> HandleAsync(GetCustomerReceiptQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CustomerReceiptQueryOutput?>.New;
        var receipt = await receipts.Query().AsNoTracking()
            .FirstOrDefaultAsync(x => x.PublicId == query.ReceiptId && x.Bill.Customer.PublicId == query.CustomerId,
                cancellationToken);

        return receipt is null
            ? output.WithError(CustomerAreaMessages.ReceiptNotFound)
            : output.WithData(new CustomerReceiptQueryOutput { Receipt = CustomerReceiptView.From(receipt) })
                .WithMessage(CustomerAreaMessages.ReceiptRetrieved);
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

/// <summary>
///     UC-28 step 1 (FR-SB-24): the seller's plan prices a subscription of the customer may move to: not archived, of a
///     product not archived, with an amount in the subscription's currency, which never changes; oldest first.
/// </summary>
public class ListCustomerChangePricesQueryHandler(
    IAsyncReadOnlyRepository<Subscription, long> subscriptions,
    IAsyncReadOnlyRepository<Price, long> prices)
    : IQueryHandlerAsync<ListCustomerChangePricesQuery, CustomerChangePricesQueryOutput>
{
    public async Task<DataOutput<CustomerChangePricesQueryOutput?>> HandleAsync(ListCustomerChangePricesQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CustomerChangePricesQueryOutput?>.New;
        var subscription = await subscriptions.Query().AsNoTracking()
            .Include(x => x.Seller)
            .Include(x => x.Price)
            .FirstOrDefaultAsync(x => x.PublicId == query.SubscriptionId &&
                                      x.Customer.PublicId == query.CustomerId && x.Customer.DeletedAt == null,
                cancellationToken);

        if (subscription is null)
        {
            return output.WithError(SubscriptionChangeMessages.SubscriptionNotFound);
        }

        var sellerId = subscription.Seller.PublicId;
        var currency = subscription.Currency;
        var found = await prices.Query().AsNoTracking()
            .Include(x => x.Product)
            .Where(x => x.Product.Seller.PublicId == sellerId && x.ArchivedAt == null &&
                        x.Product.ArchivedAt == null && x.Interval != null &&
                        (currency == "BRL" ? x.AmountBrl != null : x.AmountUsd != null))
            .OrderBy(x => x.Id)
            .ToListAsync(cancellationToken);

        return output.WithData(new CustomerChangePricesQueryOutput
        {
            Prices =
                [
                    .. found.Select(price => new CustomerPriceOption(price.PublicId, price.Product.Name,
                        price.Interval!.Value, CustomerSubscriptionView.AmountOf(price, currency)!.Value, currency,
                        price.PerSeat, price.PublicId == subscription.Price.PublicId))
                ]
        })
            .WithMessage(SubscriptionChangeMessages.PricesRetrieved);
    }
}

/// <summary>
///     UC-30 step 2, AF-01, AF-02: the bill its pay link names, to anyone holding the link, paid, void or still to pay.
/// </summary>
public class GetBillPageQueryHandler(IAsyncReadOnlyRepository<Bill, long> bills)
    : IQueryHandlerAsync<GetBillPageQuery, BillPageQueryOutput>
{
    public async Task<DataOutput<BillPageQueryOutput?>> HandleAsync(GetBillPageQuery query,
        CancellationToken cancellationToken = default)
    {
        var bill = await bills.Query().AsNoTracking()
            .Include(x => x.Seller)
            .Include(x => x.Lines)
            .Include(x => x.Subscription!).ThenInclude(x => x.Price).ThenInclude(x => x.Product)
            .FirstOrDefaultAsync(x => x.PublicId == query.BillId && x.Subscription != null, cancellationToken);

        return bill is null
            ? DataOutput<BillPageQueryOutput?>.New.WithError(BillPaymentMessages.NotFound)
            : DataOutput<BillPageQueryOutput?>.New.WithData(new BillPageQueryOutput { Bill = BillPageView.From(bill) })
                .WithMessage(BillPaymentMessages.Retrieved);
    }
}

/// <summary>UC-31: the session's customer reads their saved payment methods, newest first (FR-PM-04, FR-AU-12).</summary>
public class ListCustomerMethodsQueryHandler(IAsyncReadOnlyRepository<PaymentMethod, long> methods)
    : IQueryHandlerAsync<ListCustomerMethodsQuery, CustomerMethodsQueryOutput>
{
    public async Task<DataOutput<CustomerMethodsQueryOutput?>> HandleAsync(ListCustomerMethodsQuery query,
        CancellationToken cancellationToken = default)
    {
        var found = await methods.Query().AsNoTracking()
            .Where(x => x.Customer.PublicId == query.CustomerId && x.Customer.DeletedAt == null &&
                        x.State != SavedMethodState.Removed)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);

        return DataOutput<CustomerMethodsQueryOutput?>.New
            .WithData(new CustomerMethodsQueryOutput { Methods = [.. found.Select(CustomerMethodView.From)] })
            .WithMessage(PaymentMethodMessages.Listed);
    }
}
