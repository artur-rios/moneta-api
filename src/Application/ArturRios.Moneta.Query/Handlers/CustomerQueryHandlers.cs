using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>A customer's records, read the same way for the customer area, the seller area and the App API.</summary>
internal static class CustomerRecords
{
    /// <summary>The customer's subscriptions, newest first, with what every view of them reads.</summary>
    public static Task<List<Subscription>> SubscriptionsAsync(IAsyncReadOnlyRepository<Subscription, long> subscriptions,
        Guid customerId, CancellationToken cancellationToken) =>
        subscriptions.Query().AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.Price).ThenInclude(x => x.Product)
            .Include(x => x.ScheduledPrice).ThenInclude(x => x!.Product)
            .Include(x => x.Coupon)
            .Include(x => x.DefaultMethod)
            .Include(x => x.BackupMethod)
            .Where(x => x.Customer.PublicId == customerId)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);

    /// <summary>The customer's bills, the latest due first, with their lines and receipt.</summary>
    public static Task<List<Bill>> BillsAsync(IAsyncReadOnlyRepository<Bill, long> bills, Guid customerId,
        CancellationToken cancellationToken) =>
        bills.Query().AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.Subscription)
            .Include(x => x.Lines)
            .Include(x => x.Receipt)
            .Where(x => x.Customer.PublicId == customerId)
            .OrderByDescending(x => x.DueAt).ThenByDescending(x => x.Id)
            .ToListAsync(cancellationToken);

    /// <summary>The customer's payments, oldest first, with their bill, saved method and refunds.</summary>
    public static Task<List<Payment>> PaymentsAsync(IAsyncReadOnlyRepository<Payment, long> payments, Guid customerId,
        CancellationToken cancellationToken) =>
        payments.Query().AsNoTracking()
            .Include(x => x.Bill)
            .Include(x => x.PaymentMethod)
            .Include(x => x.Refunds)
            .Include(x => x.Dispute)
            .Where(x => x.Bill.Customer.PublicId == customerId)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);

    /// <summary>Each bill as the customer area shows it, with its payments.</summary>
    /// <param name="now">For the customer area: how each payment may be refunded (UC-33).</param>
    public static IReadOnlyList<CustomerBillView> BillViews(IEnumerable<Bill> bills, IEnumerable<Payment> payments,
        DateTimeOffset? now = null)
    {
        var paid = payments.ToLookup(x => x.Bill.PublicId);

        return [.. bills.Select(bill => CustomerBillView.From(bill, paid[bill.PublicId], now))];
    }
}

/// <summary>
///     UC-40 steps 1 and 2: any member searches the seller's customers by part of their email, name or reference,
///     ignoring case, and gets only the acting seller's (FR-CU-04, FR-AU-06); the newest first, at most
///     <see cref="Limit" />.
/// </summary>
public class SearchSellerCustomersQueryHandler(SellerAccess access, IAsyncReadOnlyRepository<Customer, long> customers)
    : IQueryHandlerAsync<SearchSellerCustomersQuery, SellerCustomersQueryOutput>
{
    /// <summary>The most customers one answer lists.</summary>
    public const int Limit = 100;

    public async Task<DataOutput<SellerCustomersQueryOutput?>> HandleAsync(SearchSellerCustomersQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<SellerCustomersQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var found = customers.Query().AsNoTracking().Where(x => x.Seller.PublicId == query.SellerId);

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            found = found.Where(x => (x.NormalizedEmail != null && x.NormalizedEmail.Contains(term)) ||
                                     (x.Name != null && x.Name.ToLower().Contains(term)) ||
                                     (x.Reference != null && x.Reference.ToLower().Contains(term)));
        }

        var listed = await found.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(Limit)
            .ToListAsync(cancellationToken);

        return output.WithData(new SellerCustomersQueryOutput
        {
            Customers = [.. listed.Select(SellerCustomerView.From)]
        })
            .WithMessage(SellerCustomerMessages.Found);
    }
}

/// <summary>
///     UC-40 step 3: any member opens a customer of the acting seller and sees their details, subscriptions, and bills
///     with their payments and refunds; another seller's customer is answered as if it did not exist (AF-03).
/// </summary>
public class GetSellerCustomerQueryHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<Customer, long> customers,
    IAsyncReadOnlyRepository<Subscription, long> subscriptions,
    IAsyncReadOnlyRepository<Bill, long> bills,
    IAsyncReadOnlyRepository<Payment, long> payments)
    : IQueryHandlerAsync<GetSellerCustomerQuery, SellerCustomerQueryOutput>
{
    public async Task<DataOutput<SellerCustomerQueryOutput?>> HandleAsync(GetSellerCustomerQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<SellerCustomerQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var customer = await customers.Query().AsNoTracking()
            .FirstOrDefaultAsync(x => x.PublicId == query.CustomerId && x.Seller.PublicId == query.SellerId,
                cancellationToken);

        if (customer is null)
        {
            return output.WithError(SellerCustomerMessages.NotFound);
        }

        var owned = await CustomerRecords.SubscriptionsAsync(subscriptions, customer.PublicId, cancellationToken);
        var billed = await CustomerRecords.BillsAsync(bills, customer.PublicId, cancellationToken);
        var paid = await CustomerRecords.PaymentsAsync(payments, customer.PublicId, cancellationToken);

        return output.WithData(new SellerCustomerQueryOutput
        {
            Customer = new SellerCustomerDetailView(customer.PublicId, customer.Email, customer.Name,
                    customer.BillingCountry, customer.TaxNumber, customer.Reference, customer.CreatedAt,
                    customer.DeletedAt, [.. owned.Select(CustomerSubscriptionView.From)],
                    CustomerRecords.BillViews(billed, paid))
        })
            .WithMessage(SellerCustomerMessages.Retrieved);
    }
}

/// <summary>
///     UC-40 step 4 (FR-CU-05): on the customer's request, an Owner or Admin exports everything Moneta keeps about them
///     for the seller as one document: their details, subscriptions, bills, payments, refunds, receipts and saved
///     methods (never a method's token). A Viewer is refused (AF-04).
/// </summary>
public class ExportSellerCustomerQueryHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<Customer, long> customers,
    IAsyncReadOnlyRepository<Subscription, long> subscriptions,
    IAsyncReadOnlyRepository<Bill, long> bills,
    IAsyncReadOnlyRepository<Payment, long> payments,
    IAsyncReadOnlyRepository<Receipt, long> receipts,
    IAsyncReadOnlyRepository<PaymentMethod, long> methods,
    TimeProvider clock)
    : IQueryHandlerAsync<ExportSellerCustomerQuery, CustomerExportQueryOutput>
{
    public async Task<DataOutput<CustomerExportQueryOutput?>> HandleAsync(ExportSellerCustomerQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CustomerExportQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.ExportCustomers,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var customer = await customers.Query().AsNoTracking().Include(x => x.Seller)
            .FirstOrDefaultAsync(x => x.PublicId == query.CustomerId && x.Seller.PublicId == query.SellerId,
                cancellationToken);

        if (customer is null)
        {
            return output.WithError(SellerCustomerMessages.NotFound);
        }

        var id = customer.PublicId;
        var owned = await CustomerRecords.SubscriptionsAsync(subscriptions, id, cancellationToken);
        var billed = await CustomerRecords.BillsAsync(bills, id, cancellationToken);
        var paid = await CustomerRecords.PaymentsAsync(payments, id, cancellationToken);
        var issued = await receipts.Query().AsNoTracking()
            .Where(x => x.Bill.Customer.PublicId == id)
            .OrderBy(x => x.Number)
            .ToListAsync(cancellationToken);
        var saved = await methods.Query().AsNoTracking()
            .Where(x => x.Customer.PublicId == id)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);

        var export = new CustomerExport(clock.GetUtcNow(), customer.Seller.Name, ExportedCustomer.From(customer),
            [.. owned.Select(subscription => AppSubscriptionView.From(subscription))],
            [.. billed.Select(AppBillView.From)],
            [.. paid.Select(AppPaymentView.From)],
            [.. paid.SelectMany(x => x.Refunds).OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).Select(AppRefundView.From)],
            [.. issued.Select(ExportedReceipt.From)],
            [.. saved.Select(CustomerMethodView.From)]);

        return output.WithData(new CustomerExportQueryOutput { Export = export })
            .WithMessage(SellerCustomerMessages.Exported);
    }
}

/// <summary>
///     UC-40, App API step 3: the app finds its seller's customers by email, ignoring case, or by its own reference.
/// </summary>
public class FindAppCustomersQueryHandler(AppAccess access, IAsyncReadOnlyRepository<Customer, long> customers)
    : IQueryHandlerAsync<FindAppCustomersQuery, AppCustomersQueryOutput>
{
    public async Task<DataOutput<AppCustomersQueryOutput?>> HandleAsync(FindAppCustomersQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<AppCustomersQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.IntegrationId, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        if (string.IsNullOrWhiteSpace(query.Email) && string.IsNullOrEmpty(query.Reference))
        {
            return output.WithError(AppCustomerMessages.LookupRequired);
        }

        var sellerId = allowed.Integration!.Seller.PublicId;
        var found = customers.Query().AsNoTracking().Where(x => x.Seller.PublicId == sellerId);

        if (!string.IsNullOrWhiteSpace(query.Email))
        {
            var email = Customer.Normalize(query.Email);
            found = found.Where(x => x.NormalizedEmail == email);
        }

        if (!string.IsNullOrEmpty(query.Reference))
        {
            found = found.Where(x => x.Reference == query.Reference);
        }

        var listed = await found.OrderBy(x => x.CreatedAt).ThenBy(x => x.Id).ToListAsync(cancellationToken);

        return output.WithData(new AppCustomersQueryOutput { Customers = [.. listed.Select(AppCustomerView.From)] })
            .WithMessage(AppCustomerMessages.Found);
    }
}

/// <summary>
///     UC-40, App API step 3: the app reads a customer of its seller by public identifier, with their subscriptions,
///     bills and payments (FR-CU-03); another seller's customer is answered as if it did not exist (AF-03).
/// </summary>
public class GetAppCustomerQueryHandler(
    AppAccess access,
    IAsyncReadOnlyRepository<Customer, long> customers,
    IAsyncReadOnlyRepository<Subscription, long> subscriptions,
    IAsyncReadOnlyRepository<Bill, long> bills,
    IAsyncReadOnlyRepository<Payment, long> payments)
    : IQueryHandlerAsync<GetAppCustomerQuery, AppCustomerQueryOutput>
{
    public async Task<DataOutput<AppCustomerQueryOutput?>> HandleAsync(GetAppCustomerQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<AppCustomerQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.IntegrationId, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var sellerId = allowed.Integration!.Seller.PublicId;
        var customer = await customers.Query().AsNoTracking()
            .FirstOrDefaultAsync(x => x.PublicId == query.CustomerId && x.Seller.PublicId == sellerId,
                cancellationToken);

        if (customer is null)
        {
            return output.WithError(AppCustomerMessages.NotFound);
        }

        var owned = await CustomerRecords.SubscriptionsAsync(subscriptions, customer.PublicId, cancellationToken);
        var billed = await CustomerRecords.BillsAsync(bills, customer.PublicId, cancellationToken);
        var paid = await CustomerRecords.PaymentsAsync(payments, customer.PublicId, cancellationToken);

        return output.WithData(new AppCustomerQueryOutput
        {
            Customer = new AppCustomerRecordsView(customer.PublicId, customer.Email, customer.Name,
                    customer.BillingCountry, customer.Reference, customer.DeletedAt,
                    [.. owned.Select(subscription => AppSubscriptionView.From(subscription))],
                    [.. billed.Select(AppBillView.From)], [.. paid.Select(AppPaymentView.From)])
        })
            .WithMessage(AppCustomerMessages.Retrieved);
    }
}
