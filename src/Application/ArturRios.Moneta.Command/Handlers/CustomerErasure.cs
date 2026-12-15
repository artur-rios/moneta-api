using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-41 (FR-CU-06 to FR-CU-08): on a customer's request, an Owner or Admin deletes their personal data. Their
///     subscriptions are canceled at once, their saved methods removed in Moneta and at the companies (again later while a
///     company cannot be reached, AF-03), then their name, email, tax number and reference are erased, with the copies
///     their checkouts hold, and the app is told by <c>customer.deleted</c>. Their bills, payments, refunds and receipts
///     stay until their retention ends (FR-CU-07, UC-42).
/// </summary>
public class EraseSellerCustomerCommandHandler(
    SellerAccess access,
    IAsyncRepository<Customer, long> customers,
    IAsyncRepository<Checkout, long> checkouts,
    IAsyncRepository<Subscription, long> subscriptions,
    IAsyncRepository<PaymentMethod, long> methods,
    SubscriptionChanges changes,
    Renewals renewals,
    MethodRemovals removals,
    IEventRecorder events,
    ITransactions transactions,
    TimeProvider clock)
    : ICommandHandlerAsync<EraseSellerCustomerCommand, ErasedCustomerCommandOutput>
{
    public async Task<DataOutput<ErasedCustomerCommandOutput?>> HandleAsync(EraseSellerCustomerCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ErasedCustomerCommandOutput?>.New;
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.EraseCustomers, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        // AF-04 (FR-AU-07).
        var customer = await customers.Query().Include(x => x.Seller)
            .FirstOrDefaultAsync(x => x.PublicId == command.CustomerId && x.Seller.PublicId == command.SellerId,
                cancellationToken);

        if (customer is null)
        {
            return output.WithError(SellerCustomerMessages.NotFound);
        }

        // AF-02.
        if (customer.DeletedAt is not null)
        {
            return output.WithError(SellerCustomerMessages.AlreadyErased);
        }

        // Step 2: their subscriptions end at once, with their open bills voided. One whose payment is still being
        // confirmed cannot end yet (FR-GW-16): nothing of the customer is erased, and the request is made again later.
        var live = await subscriptions.Query()
            .Where(x => x.Customer.PublicId == customer.PublicId && x.State != SubscriptionState.Canceled)
            .Select(x => x.Id).ToListAsync(cancellationToken);

        foreach (var id in live)
        {
            if (await changes.FindAsync(x => x.Id == id, cancellationToken) is { } subscription &&
                !await renewals.CancelNowAsync(subscription, cancellationToken))
            {
                return output.WithError(SellerCustomerMessages.PaymentSettling);
            }
        }

        // Step 2: their saved methods are no longer charged, and are removed at their companies; one a company cannot
        // remove now waits for the removal job (AF-03).
        var saved = await methods.Query().Include(x => x.PaymentAccount)
            .Where(x => x.Customer.PublicId == customer.PublicId && x.State != SavedMethodState.Removed)
            .ToListAsync(cancellationToken);

        foreach (var method in saved)
        {
            if (!(await removals.RemoveAsync(method, cancellationToken)).Success)
            {
                return output.WithError(SellerCustomerMessages.EraseFailed);
            }
        }

        // Step 3: the copies a checkout holds go too, whether it became the customer's or only named their email.
        var email = customer.NormalizedEmail;
        var sellerId = customer.Seller.PublicId;
        var copies = await checkouts.Query()
            .Where(x => x.Seller.PublicId == sellerId &&
                        ((x.Customer != null && x.Customer.PublicId == customer.PublicId) ||
                         (x.Customer == null && x.Email != null && x.Email.ToLower() == email)))
            .ToListAsync(cancellationToken);

        var erased = await transactions.RunAsync(async () =>
        {
            customer.Erase(clock.GetUtcNow());

            foreach (var checkout in copies)
            {
                checkout.EraseCustomer();

                if (!(await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success)
                {
                    return false;
                }
            }

            // Step 5 (FR-CU-08).
            await events.RecordAsync(customer.Seller, EventTypes.CustomerDeleted, AppCustomerView.From(customer),
                CancellationToken.None);

            return (await customers.UpdateAsync(customer, CancellationToken.None)).Success;
        }, CancellationToken.None);

        return erased
            ? output.WithData(new ErasedCustomerCommandOutput { Customer = SellerCustomerView.From(customer) })
                .WithMessage(SellerCustomerMessages.Erased)
            : output.WithError(SellerCustomerMessages.EraseFailed);
    }
}
