using System.Linq.Expressions;
using ArturRios.Billing.Gateway;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-28: a subscription moves to another price or number of seats, or its coupon is set or removed, whoever asks.
///     An increase is charged at once on the default method and applies once paid (FR-SB-20, FR-SB-21); a decrease is
///     scheduled for the renewal (FR-SB-23). A charge whose outcome comes later leaves the change waiting for it, and
///     the settle job or the company's notification finishes it (FR-GW-16).
/// </summary>
public sealed class SubscriptionChanges(
    IAsyncRepository<Subscription, long> subscriptions,
    IAsyncRepository<Bill, long> bills,
    IAsyncRepository<Payment, long> payments,
    IAsyncRepository<Price, long> prices,
    IAsyncRepository<Coupon, long> coupons,
    IPaymentGateways gateways,
    IEventRecorder events,
    ITransactions transactions,
    TimeProvider clock)
{
    private static DataOutput<SubscriptionChangeCommandOutput?> New => DataOutput<SubscriptionChangeCommandOutput?>.New;

    public Task<Subscription?> FindAsync(Expression<Func<Subscription, bool>> where,
        CancellationToken cancellationToken) =>
        subscriptions.Query()
            .Include(x => x.Seller)
            .Include(x => x.Customer)
            .Include(x => x.Price).ThenInclude(x => x.Product)
            .Include(x => x.ScheduledPrice).ThenInclude(x => x!.Product)
            .Include(x => x.Coupon)
            .Include(x => x.DefaultMethod).ThenInclude(x => x!.PaymentAccount)
            .FirstOrDefaultAsync(where, cancellationToken);

    /// <summary>
    ///     Steps 1 and 2: what the change asks for, checked before anything happens: a price of the subscription's
    ///     seller (AF-07) that a plan can move to (AF-01), and a quantity it allows (AF-02). An omitted price keeps the
    ///     current one, which a change of seats may keep even once archived.
    /// </summary>
    public async Task<(Price? Price, int Quantity, string? Error)> TermsAsync(Subscription subscription,
        Guid? priceId, int? quantity, CancellationToken cancellationToken)
    {
        if (quantity < 1)
        {
            return (null, 0, SubscriptionChangeMessages.QuantityInvalid);
        }

        var price = subscription.Price;

        if (priceId is { } id && id != price.PublicId)
        {
            var sellerId = subscription.Seller.PublicId;
            var found = await prices.Query().Include(x => x.Product).ThenInclude(x => x.Seller)
                .FirstOrDefaultAsync(x => x.PublicId == id && x.Product.Seller.PublicId == sellerId,
                    cancellationToken);

            if (found is null)
            {
                return (null, 0, SubscriptionChangeMessages.PriceNotFound);
            }

            if (found.ArchivedAt is not null || found.Product.ArchivedAt is not null || found.Interval is null ||
                CheckoutTotals.For(found, 1, null, subscription.Currency) is null)
            {
                return (null, 0, SubscriptionChangeMessages.PriceUnavailable);
            }

            price = found;
        }

        var seats = quantity ?? (price.PerSeat ? subscription.Quantity : 1);

        return seats > 1 && !price.PerSeat
            ? (null, 0, SubscriptionChangeMessages.QuantityInvalid)
            : (price, seats, null);
    }

    /// <summary>Why the subscription cannot be changed at all now, if it cannot.</summary>
    public async Task<string?> RefusalAsync(Subscription subscription, CancellationToken cancellationToken)
    {
        if (subscription.Seller.State == SellerState.Suspended)
        {
            return AppMessages.SellerSuspended;
        }

        // AF-10 (FR-SB-29).
        if (subscription.State is SubscriptionState.Suspended or SubscriptionState.Canceled)
        {
            return SubscriptionChangeMessages.SubscriptionClosed;
        }

        var subscriptionId = subscription.Id;

        return await bills.Query().AnyAsync(x => x.Subscription!.Id == subscriptionId &&
                                                 x.Reason == BillReason.Change && x.State == BillState.Open,
            cancellationToken)
            ? SubscriptionChangeMessages.ChangeWaiting
            : null;
    }

    /// <summary>UC-28 as one request: the terms checked, then the change made.</summary>
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> RequestAsync(Subscription subscription,
        Guid? priceId, int? quantity, CancellationToken cancellationToken)
    {
        if (priceId is null && quantity is null)
        {
            return New.WithError(SubscriptionChangeMessages.NothingToChange);
        }

        var (price, seats, error) = await TermsAsync(subscription, priceId, quantity, cancellationToken);
        error ??= await RefusalAsync(subscription, cancellationToken);

        return error is not null ? New.WithError(error) : await ChangeAsync(subscription, price!, seats);
    }

    /// <summary>
    ///     Steps 3 to 6, for terms already checked: a change that bills something is charged on the default method, and
    ///     applies only once paid (AF-05); any other applies or is scheduled at once.
    /// </summary>
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> ChangeAsync(Subscription subscription, Price price,
        int quantity)
    {
        var now = clock.GetUtcNow();
        var change = subscription.PlanChange(price, quantity, now);

        if (change.Timing != PlanChangeTiming.AtOnce || change.Total == 0)
        {
            await transactions.RunAsync(async () =>
            {
                subscription.ApplyChange(change);
                await events.RecordAsync(subscription.Seller, EventTypes.SubscriptionUpdated,
                    AppSubscriptionView.From(subscription), CancellationToken.None);

                return (await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success;
            }, CancellationToken.None);

            return Answer(subscription, null, change.Timing switch
            {
                PlanChangeTiming.AtOnce => SubscriptionChangeMessages.Changed,
                PlanChangeTiming.AtRenewal => SubscriptionChangeMessages.Scheduled,
                _ => SubscriptionChangeMessages.Kept
            });
        }

        if (subscription.DefaultMethod is not { Usable: true } method)
        {
            return New.WithError(SubscriptionChangeMessages.NoCard);
        }

        var bill = Bill.ForChange(subscription, change, now);
        var payment = Payment.Charge(bill, method, 1, now);

        // The open change bill's index keeps a second change from billing alongside this one.
        if (!await transactions.RunAsync(async () =>
                (await bills.CreateAsync(bill, CancellationToken.None)).Success &&
                (await payments.CreateAsync(payment, CancellationToken.None)).Success, CancellationToken.None))
        {
            return New.WithError(SubscriptionChangeMessages.ChangeWaiting);
        }

        var result = gateways.Gateway(method.PaymentAccount) is { } gateway
            ? await gateway.ChargeSavedMethodAsync(new SavedMethodCharge
            {
                MethodToken = method.Token,
                CustomerToken = method.CompanyCustomerToken,
                Amount = new Money(bill.Total, bill.Currency),
                Reference = payment.PublicId.ToString(),
                IdempotencyKey = payment.IdempotencyKey.ToString()
            }, CancellationToken.None)
            : GatewayResult<GatewayPayment>.Unavailable("no gateway", outcomeUnknown: false);

        switch (result.Outcome)
        {
            case GatewayOutcomes.Succeeded when result.Value!.State == GatewayPaymentStates.Succeeded:
                await PaidAsync(payment, result.Value.PaymentId);

                return Answer(subscription, bill, SubscriptionChangeMessages.Changed);

            case GatewayOutcomes.Succeeded when result.Value!.State == GatewayPaymentStates.Pending:
                payment.Reference(result.Value.PaymentId);
                await payments.UpdateAsync(payment, CancellationToken.None);

                return Answer(subscription, bill, SubscriptionChangeMessages.Waiting);

            // The company may have charged it: the settle job asks it (FR-GW-16).
            case GatewayOutcomes.Unavailable when result.OutcomeUnknown:
                return Answer(subscription, bill, SubscriptionChangeMessages.Waiting);

            default:
                await FailedAsync(payment, result.Outcome == GatewayOutcomes.Unavailable
                        ? PaymentFailureKind.CompanyFailure
                        : PaymentFailureKind.Decline,
                    result.Outcome == GatewayOutcomes.Declined ? result.Code :
                    result.Outcome == GatewayOutcomes.NeedsCustomer ? Renewals.NeedsCustomerReason : null,
                    result.Value?.PaymentId);

                return New.WithError(SubscriptionChangeMessages.Declined);
        }
    }

    /// <summary>
    ///     A change bill's pending payment, once its outcome is known: paid, the change applies; failed, or never taken,
    ///     nothing changes. A change is charged once, on the default method only.
    /// </summary>
    public async Task SettledAsync(Payment payment, GatewayPaymentStates? state, string? companyReference)
    {
        switch (state)
        {
            case GatewayPaymentStates.Succeeded:
                await PaidAsync(payment, companyReference);
                break;
            case GatewayPaymentStates.Pending:
                payment.Reference(companyReference);
                await payments.UpdateAsync(payment, CancellationToken.None);
                break;
            case null:
                await FailedAsync(payment, PaymentFailureKind.CompanyFailure, null, null);
                break;
            case GatewayPaymentStates.NeedsCustomer:
                await FailedAsync(payment, PaymentFailureKind.Decline, Renewals.NeedsCustomerReason, companyReference);
                break;
            default:
                await FailedAsync(payment, PaymentFailureKind.Decline, null, companyReference);
                break;
        }
    }

    private Task PaidAsync(Payment payment, string? companyReference) =>
        transactions.RunAsync(async () =>
        {
            var now = clock.GetUtcNow();
            var bill = payment.Bill;
            var subscription = bill.Subscription!;

            bill.MarkPaid(now);
            payment.Succeed(companyReference, now);
            subscription.ApplyChange(bill);
            await events.RecordAsync(bill.Seller, EventTypes.BillPaid, AppBillView.From(bill), CancellationToken.None);
            await events.RecordAsync(bill.Seller, EventTypes.SubscriptionUpdated,
                AppSubscriptionView.From(subscription), CancellationToken.None);

            return (await payments.UpdateAsync(payment, CancellationToken.None)).Success &&
                   (await bills.UpdateAsync(bill, CancellationToken.None)).Success &&
                   (await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success;
        }, CancellationToken.None);

    /// <summary>AF-05: the charge failed; the bill is voided, as nothing is owed, and the app is told.</summary>
    private Task FailedAsync(Payment payment, PaymentFailureKind kind, string? reason, string? companyReference) =>
        transactions.RunAsync(async () =>
        {
            payment.Fail(kind, reason, companyReference, clock.GetUtcNow());
            payment.Bill.Void();
            await events.RecordAsync(payment.Bill.Seller, EventTypes.PaymentFailed, AppPaymentView.From(payment),
                CancellationToken.None);

            return (await payments.UpdateAsync(payment, CancellationToken.None)).Success &&
                   (await bills.UpdateAsync(payment.Bill, CancellationToken.None)).Success;
        }, CancellationToken.None);

    /// <summary>
    ///     AF-03 (FR-CP-04): a coupon of the subscription's seller, by its code, that can apply to the subscription.
    /// </summary>
    public async Task<(Coupon? Coupon, string? Error)> CouponAsync(Subscription subscription, string? code,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return (null, SubscriptionChangeMessages.CouponRequired);
        }

        var normalized = Coupon.Normalize(code);
        var sellerId = subscription.Seller.PublicId;
        var coupon = await coupons.Query().Include(x => x.Products)
            .FirstOrDefaultAsync(x => x.Seller.PublicId == sellerId && x.NormalizedCode == normalized,
                cancellationToken);

        if (coupon is null)
        {
            return (null, CheckoutMessages.CouponUnknown);
        }

        if (Holds(subscription, coupon))
        {
            return (coupon, null);
        }

        if (coupon.Currency is { } currency && currency != subscription.Currency)
        {
            return (null, SubscriptionChangeMessages.CouponCurrency);
        }

        return coupon.RefusalFor(subscription.Price, clock.GetUtcNow()) switch
        {
            null => (coupon, null),
            CouponRefusal.Archived => (null, CheckoutMessages.CouponArchived),
            CouponRefusal.Expired => (null, CheckoutMessages.CouponExpired),
            CouponRefusal.UsedUp => (null, CheckoutMessages.CouponUsedUp),
            CouponRefusal.NotForProduct => (null, CheckoutMessages.CouponNotForProduct),
            _ => (null, SubscriptionChangeMessages.CouponCurrency)
        };
    }

    /// <summary>
    ///     FR-CP-07: sets the coupon, from the next bill on, or removes it with <see langword="null" />. Setting the
    ///     coupon the subscription already has changes nothing.
    /// </summary>
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> SetCouponAsync(Subscription subscription,
        Coupon? coupon)
    {
        var message = coupon is null ? SubscriptionChangeMessages.CouponRemoved : SubscriptionChangeMessages.CouponSet;

        if (coupon is null ? subscription.Coupon is null : Holds(subscription, coupon))
        {
            return Answer(subscription, null, message);
        }

        await transactions.RunAsync(async () =>
        {
            subscription.SetCoupon(coupon);
            await events.RecordAsync(subscription.Seller, EventTypes.SubscriptionUpdated,
                AppSubscriptionView.From(subscription), CancellationToken.None);

            return (coupon is null || (await coupons.UpdateAsync(coupon, CancellationToken.None)).Success) &&
                   (await subscriptions.UpdateAsync(subscription, CancellationToken.None)).Success;
        }, CancellationToken.None);

        return Answer(subscription, null, message);
    }

    private static bool Holds(Subscription subscription, Coupon coupon) =>
        ReferenceEquals(subscription.Coupon, coupon) || (coupon.Id != 0 && coupon.Id == subscription.CouponId);

    private static DataOutput<SubscriptionChangeCommandOutput?> Answer(Subscription subscription, Bill? bill,
        string message) =>
        New.WithData(new SubscriptionChangeCommandOutput
        {
            Subscription = AppSubscriptionView.From(subscription),
            Bill = bill is null ? null : AppBillView.From(bill)
        }).WithMessage(message);
}

/// <summary>UC-28 by the customer, in their session: only their own subscriptions (AF-07, FR-AU-12).</summary>
public class ChangeCustomerSubscriptionCommandHandler(SubscriptionChanges changes)
    : ICommandHandlerAsync<ChangeCustomerSubscriptionCommand, SubscriptionChangeCommandOutput>
{
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> HandleAsync(
        ChangeCustomerSubscriptionCommand command, CancellationToken cancellationToken = default)
    {
        var subscription = await changes.FindAsync(x => x.PublicId == command.SubscriptionId &&
                                                        x.Customer.PublicId == command.CustomerId &&
                                                        x.Customer.DeletedAt == null, cancellationToken);

        return subscription is null
            ? DataOutput<SubscriptionChangeCommandOutput?>.New.WithError(
                SubscriptionChangeMessages.SubscriptionNotFound)
            : await changes.RequestAsync(subscription, command.PriceId, command.Quantity, cancellationToken);
    }
}

/// <summary>UC-28 by the seller's app (AF-07, AF-09).</summary>
public class ChangeAppSubscriptionCommandHandler(AppAccess access, SubscriptionChanges changes)
    : ICommandHandlerAsync<ChangeAppSubscriptionCommand, SubscriptionChangeCommandOutput>
{
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> HandleAsync(ChangeAppSubscriptionCommand command,
        CancellationToken cancellationToken = default)
    {
        var (subscription, error) = await AppSubscriptions.FindAsync(access, changes, command.IntegrationId,
            command.SubscriptionId, cancellationToken);

        return subscription is null
            ? DataOutput<SubscriptionChangeCommandOutput?>.New.WithErrors(error)
            : await changes.RequestAsync(subscription, command.PriceId, command.Quantity, cancellationToken);
    }
}

/// <summary>FR-CP-07: the app sets a subscription's coupon (AF-03).</summary>
public class SetAppSubscriptionCouponCommandHandler(AppAccess access, SubscriptionChanges changes)
    : ICommandHandlerAsync<SetAppSubscriptionCouponCommand, SubscriptionChangeCommandOutput>
{
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> HandleAsync(
        SetAppSubscriptionCouponCommand command, CancellationToken cancellationToken = default)
    {
        var (subscription, errors) = await AppSubscriptions.FindAsync(access, changes, command.IntegrationId,
            command.SubscriptionId, cancellationToken);

        if (subscription is null)
        {
            return DataOutput<SubscriptionChangeCommandOutput?>.New.WithErrors(errors);
        }

        var (coupon, error) = await changes.CouponAsync(subscription, command.CouponCode, cancellationToken);
        error ??= await changes.RefusalAsync(subscription, cancellationToken);

        return error is not null
            ? DataOutput<SubscriptionChangeCommandOutput?>.New.WithError(error)
            : await changes.SetCouponAsync(subscription, coupon);
    }
}

/// <summary>FR-CP-07: the app removes a subscription's coupon.</summary>
public class RemoveAppSubscriptionCouponCommandHandler(AppAccess access, SubscriptionChanges changes)
    : ICommandHandlerAsync<RemoveAppSubscriptionCouponCommand, SubscriptionChangeCommandOutput>
{
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> HandleAsync(
        RemoveAppSubscriptionCouponCommand command, CancellationToken cancellationToken = default)
    {
        var (subscription, errors) = await AppSubscriptions.FindAsync(access, changes, command.IntegrationId,
            command.SubscriptionId, cancellationToken);

        if (subscription is null)
        {
            return DataOutput<SubscriptionChangeCommandOutput?>.New.WithErrors(errors);
        }

        return await changes.RefusalAsync(subscription, cancellationToken) is { } error
            ? DataOutput<SubscriptionChangeCommandOutput?>.New.WithError(error)
            : await changes.SetCouponAsync(subscription, null);
    }
}

/// <summary>
///     UC-28 by an Owner or Admin (AF-08): the price, the seats and the coupon in one request, every part checked before
///     anything is charged or changed.
/// </summary>
public class ChangeSellerSubscriptionCommandHandler(
    SellerAccess access,
    SubscriptionChanges changes,
    SubscriptionHistory history)
    : ICommandHandlerAsync<ChangeSellerSubscriptionCommand, SubscriptionChangeCommandOutput>
{
    public async Task<DataOutput<SubscriptionChangeCommandOutput?>> HandleAsync(
        ChangeSellerSubscriptionCommand command, CancellationToken cancellationToken = default)
    {
        var output = DataOutput<SubscriptionChangeCommandOutput?>.New;
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageSubscriptions, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var subscription = await changes.FindAsync(x => x.PublicId == command.SubscriptionId &&
                                                        x.Seller.PublicId == command.SellerId, cancellationToken);

        if (subscription is null)
        {
            return output.WithError(SubscriptionChangeMessages.SubscriptionNotFound);
        }

        var changesPlan = command.PriceId is not null || command.Quantity is not null;
        var changesCoupon = command.CouponCode is not null || command.RemoveCoupon;

        if (!changesPlan && !changesCoupon)
        {
            return output.WithError(SubscriptionChangeMessages.NothingToChange);
        }

        Price? price = null;
        var quantity = 0;
        Coupon? coupon = null;
        string? error = null;

        if (changesPlan)
        {
            (price, quantity, error) = await changes.TermsAsync(subscription, command.PriceId, command.Quantity,
                cancellationToken);
        }

        if (error is null && command.CouponCode is not null && !command.RemoveCoupon)
        {
            (coupon, error) = await changes.CouponAsync(subscription, command.CouponCode, cancellationToken);
        }

        error ??= await changes.RefusalAsync(subscription, cancellationToken);

        if (error is not null)
        {
            return output.WithError(error);
        }

        return await history.RecordAsync(subscription, command.ActingIdentityId,
            () => ApplyAsync(subscription, changesPlan, price, quantity, changesCoupon, coupon));
    }

    private async Task<DataOutput<SubscriptionChangeCommandOutput?>> ApplyAsync(Subscription subscription,
        bool changesPlan, Price? price, int quantity, bool changesCoupon, Coupon? coupon)
    {
        DataOutput<SubscriptionChangeCommandOutput?>? planned = null;

        if (changesPlan)
        {
            planned = await changes.ChangeAsync(subscription, price!, quantity);

            if (!planned.Success || !changesCoupon)
            {
                return planned;
            }
        }

        var couponed = await changes.SetCouponAsync(subscription, coupon);

        return planned is null
            ? couponed
            : planned.WithData(new SubscriptionChangeCommandOutput
            {
                Subscription = couponed.Data!.Subscription,
                Bill = planned.Data!.Bill
            }).WithMessage(couponed.Messages.Single());
    }
}

/// <summary>A subscription of the app's seller, for the App API (AF-07, AF-09; FR-PL-12).</summary>
internal static class AppSubscriptions
{
    public static async Task<(Subscription? Subscription, IReadOnlyList<string> Errors)> FindAsync(AppAccess access,
        SubscriptionChanges changes, Guid integrationId, Guid subscriptionId, CancellationToken cancellationToken)
    {
        var allowed = await access.CheckAsync(integrationId, cancellationToken);

        if (!allowed.Allowed)
        {
            return (null, allowed.Errors);
        }

        var sellerId = allowed.Integration!.Seller.PublicId;
        var subscription = await changes.FindAsync(x => x.PublicId == subscriptionId && x.Seller.PublicId == sellerId,
            cancellationToken);

        return subscription is null ? (null, [SubscriptionChangeMessages.SubscriptionNotFound]) : (subscription, []);
    }
}
