using ArturRios.Billing.Gateway;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Emails;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Email;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.RateLimiting;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>The checks every step of the page shares, and its answer.</summary>
internal static class CheckoutPageSteps
{
    /// <summary>AF-01, AF-02: the checkout exists and still takes a payment.</summary>
    public static string? Refusal(Checkout? checkout, DateTimeOffset now) =>
        checkout is null ? CheckoutPageMessages.NotFound
        : !checkout.CanPay(now) ? CheckoutPageMessages.NotPayable
        : null;

    public static async Task<DataOutput<CheckoutPageCommandOutput?>> AnswerAsync(CheckoutPages pages,
        Checkout checkout, CardOutcome outcome, CardEntryView? entry, CancellationToken cancellationToken)
    {
        var output = DataOutput<CheckoutPageCommandOutput?>.New.WithData(new CheckoutPageCommandOutput
        {
            Checkout = await pages.ViewAsync(checkout, cancellationToken),
            CardEntry = entry,
            CustomerAction = outcome.CustomerAction
        });

        return outcome.Error is { } error ? output.WithError(error) : output.WithMessage(outcome.Message!);
    }
}

/// <summary>
///     UC-20 steps 2 and 3 (FR-CK-07, FR-CK-08): the customer's details set the currency and the total. An email the app
///     gave stays (FR-CK-36, AF-17); on a checkout opened without one, an email that is already a customer's is sent a
///     code, saved with the details and handed to Hermes once they are, and no payment joins that customer until the code
///     comes back (FR-CK-37, AF-18). Each email has its own budget of codes, as it has of session links (NFR-11).
/// </summary>
public class SetCheckoutCustomerCommandHandler(
    CheckoutPages pages,
    IAsyncRepository<Checkout, long> checkouts,
    IValidator<SetCheckoutCustomerCommand> validator,
    CheckoutPayments payments,
    IAsyncRepository<OutgoingEmail, long> emails,
    IEmailOutbox outbox,
    IEmailDispatcher dispatcher,
    ITargetRateLimiter limiter,
    ITransactions transactions)
    : ICommandHandlerAsync<SetCheckoutCustomerCommand, CheckoutPageCommandOutput>
{
    public const string RateLimitScope = "checkout-code";

    public async Task<DataOutput<CheckoutPageCommandOutput?>> HandleAsync(SetCheckoutCustomerCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CheckoutPageCommandOutput?>.New;
        var checkout = await pages.FindAsync(command.CheckoutId, cancellationToken);

        if (CheckoutPageSteps.Refusal(checkout, pages.Now) is { } refusal)
        {
            return output.WithError(refusal);
        }

        // AF-04.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        // AF-17.
        if (!checkout!.KeepsEmail(command.Email!))
        {
            return output.WithError(CheckoutPageMessages.EmailFixed);
        }

        var country = command.BillingCountry!.Trim().ToUpperInvariant();
        var tax = country == "BR" && !string.IsNullOrWhiteSpace(command.TaxNumber) ? command.TaxNumber : null;

        // The seller issues invoices: a Brazilian customer gives their CPF or CNPJ (FR-CK-07).
        if (country == "BR" && tax is null && checkout.Seller.InvoicesOn)
        {
            return output.WithError(CheckoutPageMessages.TaxNumberRequired);
        }

        // AF-18: a customer's email the app did not vouch for, and not already confirmed on this checkout.
        var typed = command.Email!.Trim();
        var confirmed = checkout.EmailConfirmedAt is not null &&
                        string.Equals(checkout.Email, typed, StringComparison.OrdinalIgnoreCase);
        var customer = checkout.EmailFixed || confirmed
            ? null
            : await payments.FindCustomerAsync(checkout.Seller, typed, cancellationToken);

        if (customer is not null && !limiter.TryAcquire(RateLimitScope, command.Email!))
        {
            return output.WithError(CheckoutPageMessages.TooManyCodes);
        }

        // AF-03.
        if (!checkout.SetCustomerDetails(command.Email!, command.Name!, country, tax))
        {
            return output.WithError(CheckoutPageMessages.NoAmountInCurrency);
        }

        if (customer is null)
        {
            if (!(await checkouts.UpdateAsync(checkout, cancellationToken)).Success)
            {
                return output.WithError(CheckoutPageMessages.NotPayable);
            }

            return await CheckoutPageSteps.AnswerAsync(pages, checkout,
                new CardOutcome(CheckoutPageMessages.DetailsSaved, null), null, cancellationToken);
        }

        var code = checkout.IssueEmailCode(pages.Now);
        var email = outbox.Queue(CheckoutEmails.EmailCode(customer, checkout.Seller, code, Checkout.EmailCodeLifetime));
        var saved = await transactions.RunAsync(async () =>
            (await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success &&
            (await emails.CreateAsync(email, CancellationToken.None)).Success, cancellationToken);

        if (!saved)
        {
            return output.WithError(CheckoutPageMessages.NotPayable);
        }

        dispatcher.Dispatch(email);

        return await CheckoutPageSteps.AnswerAsync(pages, checkout,
            new CardOutcome(CheckoutPageMessages.EmailCodeSent, null), null, cancellationToken);
    }
}

/// <summary>
///     UC-20 AF-18 (FR-CK-37): the code sent to a customer's email comes back. A wrong one spends a try; once the tries
///     are used up or 15 minutes have passed, the code no longer works and the customer gives their details again for a
///     new one. A check whose save loses to another at once is answered as unsaved, so parallel guesses gain nothing.
/// </summary>
public class ConfirmCheckoutEmailCommandHandler(CheckoutPages pages, IAsyncRepository<Checkout, long> checkouts)
    : ICommandHandlerAsync<ConfirmCheckoutEmailCommand, CheckoutPageCommandOutput>
{
    public async Task<DataOutput<CheckoutPageCommandOutput?>> HandleAsync(ConfirmCheckoutEmailCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CheckoutPageCommandOutput?>.New;
        var checkout = await pages.FindAsync(command.CheckoutId, cancellationToken);

        if (CheckoutPageSteps.Refusal(checkout, pages.Now) is { } refusal)
        {
            return output.WithError(refusal);
        }

        if (string.IsNullOrWhiteSpace(command.Code))
        {
            return output.WithError(CheckoutPageMessages.EmailCodeMissing);
        }

        var check = checkout!.ConfirmEmail(command.Code, pages.Now);

        if (!(await checkouts.UpdateAsync(checkout, cancellationToken)).Success)
        {
            return output.WithError(CheckoutPageMessages.NotPayable);
        }

        return await CheckoutPageSteps.AnswerAsync(pages, checkout, check switch
        {
            EmailCodeChecks.Confirmed => new CardOutcome(CheckoutPageMessages.EmailConfirmed, null),
            EmailCodeChecks.Wrong => CardOutcome.Failed(CheckoutPageMessages.EmailCodeWrong),
            _ => CardOutcome.Failed(CheckoutPageMessages.EmailCodeSpent)
        }, null, cancellationToken);
    }
}

/// <summary>UC-20 step 4, AF-11 (FR-CP-08): a coupon the customer types, when the seller allows it.</summary>
public class ApplyCheckoutCouponCommandHandler(
    CheckoutPages pages,
    IAsyncRepository<Checkout, long> checkouts,
    IAsyncReadOnlyRepository<Coupon, long> coupons)
    : ICommandHandlerAsync<ApplyCheckoutCouponCommand, CheckoutPageCommandOutput>
{
    public async Task<DataOutput<CheckoutPageCommandOutput?>> HandleAsync(ApplyCheckoutCouponCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CheckoutPageCommandOutput?>.New;
        var checkout = await pages.FindAsync(command.CheckoutId, cancellationToken);

        if (CheckoutPageSteps.Refusal(checkout, pages.Now) is { } refusal)
        {
            return output.WithError(refusal);
        }

        if (!checkout!.Seller.CustomerCouponCodes)
        {
            return output.WithError(CheckoutPageMessages.CouponCodesNotAllowed);
        }

        if (string.IsNullOrWhiteSpace(command.Code))
        {
            return output.WithError(CheckoutPageMessages.CouponCodeRequired);
        }

        var code = Coupon.Normalize(command.Code);
        var sellerId = checkout.Seller.Id;
        var coupon = await coupons.Query().Include(x => x.Products)
            .FirstOrDefaultAsync(x => x.SellerId == sellerId && x.NormalizedCode == code, cancellationToken);

        if (coupon is null)
        {
            return output.WithError(CheckoutMessages.CouponUnknown);
        }

        // AF-06; a fixed amount in another currency than the customer's (FR-CP-04).
        var refusedFor = coupon.RefusalFor(checkout.Price, pages.Now) ??
                         (coupon.AmountOff is not null && checkout.Currency is { } currency &&
                          coupon.Currency != currency
                             ? CouponRefusal.Currency
                             : null);

        if (refusedFor is { } refusal2)
        {
            return output.WithError(refusal2 switch
            {
                CouponRefusal.Archived => CheckoutMessages.CouponArchived,
                CouponRefusal.Expired => CheckoutMessages.CouponExpired,
                CouponRefusal.UsedUp => CheckoutMessages.CouponUsedUp,
                CouponRefusal.NotForProduct => CheckoutMessages.CouponNotForProduct,
                _ => CheckoutMessages.CouponCurrency
            });
        }

        checkout.ApplyCoupon(coupon);

        if (!(await checkouts.UpdateAsync(checkout, cancellationToken)).Success)
        {
            return output.WithError(CheckoutPageMessages.NotPayable);
        }

        return await CheckoutPageSteps.AnswerAsync(pages, checkout,
            new CardOutcome(CheckoutPageMessages.CouponApplied, null), null, cancellationToken);
    }
}

/// <summary>The customer takes their coupon off.</summary>
public class RemoveCheckoutCouponCommandHandler(CheckoutPages pages, IAsyncRepository<Checkout, long> checkouts)
    : ICommandHandlerAsync<RemoveCheckoutCouponCommand, CheckoutPageCommandOutput>
{
    public async Task<DataOutput<CheckoutPageCommandOutput?>> HandleAsync(RemoveCheckoutCouponCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CheckoutPageCommandOutput?>.New;
        var checkout = await pages.FindAsync(command.CheckoutId, cancellationToken);

        if (CheckoutPageSteps.Refusal(checkout, pages.Now) is { } refusal)
        {
            return output.WithError(refusal);
        }

        checkout!.RemoveCoupon();

        if (!(await checkouts.UpdateAsync(checkout, cancellationToken)).Success)
        {
            return output.WithError(CheckoutPageMessages.NotPayable);
        }

        return await CheckoutPageSteps.AnswerAsync(pages, checkout,
            new CardOutcome(CheckoutPageMessages.CouponRemoved, null), null, cancellationToken);
    }
}

/// <summary>
///     UC-20 step 5 (FR-CK-10, FR-CK-11, FR-CK-33): the card fields of the first account in the seller's card order
///     that has not failed the checkout (AF-06), for what the checkout will do with the card.
/// </summary>
public class PrepareCardEntryCommandHandler(CheckoutPages pages, CheckoutPayments payments, IPaymentGateways gateways)
    : ICommandHandlerAsync<PrepareCardEntryCommand, CheckoutPageCommandOutput>
{
    public async Task<DataOutput<CheckoutPageCommandOutput?>> HandleAsync(PrepareCardEntryCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CheckoutPageCommandOutput?>.New;
        var checkout = await pages.FindAsync(command.CheckoutId, cancellationToken);

        if (checkout is null)
        {
            return output.WithError(CheckoutPageMessages.NotFound);
        }

        // AF-13 (FR-PL-12).
        if (checkout.Seller.State == SellerState.Suspended)
        {
            return output.WithError(CheckoutPageMessages.SellerCannotTakePayments);
        }

        if (CheckoutPageSteps.Refusal(checkout, pages.Now) is { } refusal)
        {
            return output.WithError(refusal);
        }

        if (checkout.Currency is null)
        {
            return output.WithError(CheckoutPageMessages.DetailsMissing);
        }

        if (CheckoutPayments.IsFree(checkout))
        {
            return output.WithError(CheckoutPageMessages.NoCardNeeded);
        }

        // AF-18 (FR-CK-37).
        if (await payments.EmailUnprovenAsync(checkout, cancellationToken))
        {
            return output.WithError(CheckoutPageMessages.EmailCodeRequired);
        }

        // AF-05.
        var accounts = await pages.CardAccountsAsync(checkout, cancellationToken);

        if (accounts.Count == 0)
        {
            return output.WithError(CheckoutPageMessages.CardNotOffered);
        }

        var customer = await payments.FindCustomerAsync(checkout, cancellationToken);
        var mode = CheckoutPayments.ModeFor(checkout, customer);
        var amount = new Money(mode == CardEntryModes.Save ? 0 : checkout.Total!.Value, checkout.Currency);

        // FR-CK-10, AF-06: the first account of the order that has not failed this checkout; one that cannot show its
        // fields now fails it too, and the next is tried.
        foreach (var account in accounts.Where(x => !checkout.FailedAt(x)))
        {
            var entry = gateways.CardGateway(account) is { } gateway
                ? await gateway.PrepareCardEntryAsync(new CardEntryRequest
                {
                    Amount = amount,
                    Mode = mode,
                    Reference = checkout.PublicId.ToString(),
                    CustomerToken = await payments.CustomerTokenAsync(customer, account, cancellationToken)
                }, cancellationToken)
                : null;

            if (entry?.Outcome != GatewayOutcomes.Succeeded)
            {
                checkout.AccountFailed(account);
                continue;
            }

            checkout.StartAttempt(account, Guid.NewGuid());

            if (!await payments.SaveAsync(checkout))
            {
                return output.WithError(CheckoutPageMessages.NotPayable);
            }

            return await CheckoutPageSteps.AnswerAsync(pages, checkout,
                new CardOutcome(CheckoutPageMessages.CardEntryReady, null),
                new CardEntryView(entry.Value!.Company, entry.Value.ClientKey, entry.Value.ClientData, mode.ToString(),
                    amount.Amount, amount.CurrencyCode), cancellationToken);
        }

        // AF-07: every card account failed.
        await payments.SaveAsync(checkout);

        return output.WithError(CheckoutPageMessages.CardUnavailable);
    }
}

/// <summary>
///     UC-20 steps 6 to 13, by card; UC-24 step 3, by manual Pix. Whatever the method, the seller must be active
///     (FR-PL-12), the checkout payable with the customer's details, and the email proven (FR-CK-37).
/// </summary>
public class PayCheckoutCommandHandler(CheckoutPages pages, CheckoutPayments payments, ManualPixPayments manualPix)
    : ICommandHandlerAsync<PayCheckoutCommand, CheckoutPageCommandOutput>
{
    public async Task<DataOutput<CheckoutPageCommandOutput?>> HandleAsync(PayCheckoutCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CheckoutPageCommandOutput?>.New;
        var checkout = await pages.FindAsync(command.CheckoutId, cancellationToken);

        if (checkout is null)
        {
            return output.WithError(CheckoutPageMessages.NotFound);
        }

        if (checkout.Seller.State == SellerState.Suspended)
        {
            return output.WithError(CheckoutPageMessages.SellerCannotTakePayments);
        }

        if (CheckoutPageSteps.Refusal(checkout, pages.Now) is { } refusal)
        {
            return output.WithError(refusal);
        }

        if (checkout.Currency is null)
        {
            return output.WithError(CheckoutPageMessages.DetailsMissing);
        }

        // AF-18 (FR-CK-37).
        if (await payments.EmailUnprovenAsync(checkout, cancellationToken))
        {
            return output.WithError(CheckoutPageMessages.EmailCodeRequired);
        }

        var outcome = command.Method switch
        {
            null or PaymentKind.Card => await payments.PayAsync(checkout, command.EntryToken, cancellationToken),
            PaymentKind.ManualPix => await manualPix.StartAsync(checkout, cancellationToken),
            _ => CardOutcome.Failed(CheckoutPageMessages.MethodNotOffered)
        };

        return await CheckoutPageSteps.AnswerAsync(pages,
            await pages.FindAsync(command.CheckoutId, CancellationToken.None) ?? checkout, outcome, null,
            CancellationToken.None);
    }
}

/// <summary>UC-20 step 8: the page asks again after the customer's bank step.</summary>
public class RefreshCheckoutCommandHandler(CheckoutPages pages, CheckoutPayments payments)
    : ICommandHandlerAsync<RefreshCheckoutCommand, CheckoutPageCommandOutput>
{
    public async Task<DataOutput<CheckoutPageCommandOutput?>> HandleAsync(RefreshCheckoutCommand command,
        CancellationToken cancellationToken = default)
    {
        var checkout = await pages.FindAsync(command.CheckoutId, cancellationToken);

        if (checkout is null)
        {
            return DataOutput<CheckoutPageCommandOutput?>.New.WithError(CheckoutPageMessages.NotFound);
        }

        var outcome = await payments.RefreshAsync(checkout, cancellationToken);

        return await CheckoutPageSteps.AnswerAsync(pages,
            await pages.FindAsync(command.CheckoutId, CancellationToken.None) ?? checkout, outcome, null,
            CancellationToken.None);
    }
}
