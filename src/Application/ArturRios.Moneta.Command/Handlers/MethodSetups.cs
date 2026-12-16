using ArturRios.Billing.Gateway;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Customers;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-31: a customer adds a card for one of their subscriptions, typed into the company's fields at the first account
///     of the seller's card order in the subscription's currency (FR-PM-01), and saved as the company's tokens alone
///     (FR-PM-04) once confirmed, its bank's step included (FR-GW-17). PayPal and Pix Automático come in a later release.
/// </summary>
public sealed class MethodSetups(
    IAsyncRepository<MethodSetup, long> setups,
    IAsyncRepository<PaymentMethod, long> methods,
    IAsyncRepository<Subscription, long> subscriptions,
    IAsyncReadOnlyRepository<PaymentOrderEntry, long> orders,
    IPaymentGateways gateways,
    ITransactions transactions,
    TimeProvider clock)
{
    private static DataOutput<MethodSetupCommandOutput?> New => DataOutput<MethodSetupCommandOutput?>.New;

    /// <summary>The customer's live subscription <paramref name="subscriptionId" /> (AF-06).</summary>
    public Task<Subscription?> SubscriptionAsync(Guid customerId, Guid subscriptionId,
        CancellationToken cancellationToken) =>
        subscriptions.Query().Include(x => x.Customer).Include(x => x.Seller)
            .Include(x => x.DefaultMethod).ThenInclude(x => x!.PaymentAccount)
            .Include(x => x.BackupMethod).ThenInclude(x => x!.PaymentAccount)
            .FirstOrDefaultAsync(x => x.PublicId == subscriptionId && x.Customer.PublicId == customerId &&
                                      x.Customer.DeletedAt == null, cancellationToken);

    /// <summary>The customer's setup <paramref name="setupId" /> (AF-06).</summary>
    public Task<MethodSetup?> SetupAsync(Guid customerId, Guid setupId, CancellationToken cancellationToken) =>
        Setups().FirstOrDefaultAsync(x => x.PublicId == setupId && x.Customer.PublicId == customerId &&
                                          x.Customer.DeletedAt == null, cancellationToken);

    private IQueryable<MethodSetup> Setups() => setups.Query()
        .Include(x => x.Customer).ThenInclude(x => x.Seller)
        .Include(x => x.Subscription)
        .Include(x => x.PaymentAccount)
        .Include(x => x.PaymentMethod).ThenInclude(x => x!.PaymentAccount);

    /// <summary>Steps 1 and 2: a setup for the subscription, and its card fields.</summary>
    public async Task<DataOutput<MethodSetupCommandOutput?>> StartAsync(Subscription subscription,
        CancellationToken cancellationToken)
    {
        if (subscription.State == SubscriptionState.Canceled)
        {
            return New.WithError(PaymentMethodMessages.SubscriptionCanceled);
        }

        var setup = MethodSetup.Start(subscription, clock.GetUtcNow());
        await setups.CreateAsync(setup, CancellationToken.None);

        return await PrepareCardEntryAsync(setup, cancellationToken);
    }

    /// <summary>Step 2 and AF-01: the card fields of the first account of the order that has not failed this setup.</summary>
    public async Task<DataOutput<MethodSetupCommandOutput?>> PrepareCardEntryAsync(MethodSetup setup,
        CancellationToken cancellationToken)
    {
        if (setup.Saved)
        {
            return New.WithError(PaymentMethodMessages.AlreadySaved);
        }

        var sellerId = setup.Customer.Seller.Id;
        var currency = setup.Currency;
        var accounts = await orders.Query()
            .Where(x => x.SellerId == sellerId && x.Currency == currency && x.Method == PaymentMethodKind.Card &&
                        x.PaymentAccount.State == PaymentAccountState.Active)
            .OrderBy(x => x.Position).Select(x => x.PaymentAccount).ToListAsync(cancellationToken);

        if (accounts.Count == 0)
        {
            return New.WithError(PaymentMethodMessages.CardNotOffered);
        }

        var amount = new Money(0, currency);

        foreach (var account in accounts.Where(x => !setup.FailedAt(x)))
        {
            var entry = gateways.CardGateway(account) is { } gateway
                ? await gateway.PrepareCardEntryAsync(new CardEntryRequest
                {
                    Amount = amount,
                    Mode = CardEntryModes.Save,
                    Reference = setup.PublicId.ToString(),
                    CustomerToken = await CustomerTokenAsync(setup, account, cancellationToken)
                }, cancellationToken)
                : null;

            if (entry?.Outcome != GatewayOutcomes.Succeeded)
            {
                setup.AccountFailed(account);
                continue;
            }

            // A new attempt leaves any bank step of an earlier one behind: saving a card charges nothing.
            setup.StartAttempt(account, Guid.NewGuid());
            await setups.UpdateAsync(setup, CancellationToken.None);

            return Answer(setup, PaymentMethodMessages.CardEntryReady, cardEntry: new CardEntryView(
                entry.Value!.Company, entry.Value.ClientKey, entry.Value.ClientData, CardEntryModes.Save.ToString(),
                amount.Amount, amount.CurrencyCode));
        }

        await setups.UpdateAsync(setup, CancellationToken.None);

        return New.WithError(PaymentMethodMessages.CardUnavailable);
    }

    /// <summary>Step 5: the card the fields gave is confirmed at the attempt's account, and saved.</summary>
    public async Task<DataOutput<MethodSetupCommandOutput?>> SaveAsync(MethodSetup setup, string? entryToken)
    {
        if (setup.Saved)
        {
            return New.WithError(PaymentMethodMessages.AlreadySaved);
        }

        if (setup is not { AttemptKey: { } key, PaymentAccount: { } account })
        {
            return New.WithError(PaymentMethodMessages.CardEntryMissing);
        }

        if (string.IsNullOrWhiteSpace(entryToken))
        {
            return New.WithError(PaymentMethodMessages.EntryTokenRequired);
        }

        // AF-01: the account cannot be used now; the card fields are loaded from the next one.
        if (gateways.CardGateway(account) is not { } gateway)
        {
            setup.AccountFailed(account);
            setup.Release();
            await setups.UpdateAsync(setup, CancellationToken.None);

            return New.WithError(PaymentMethodMessages.CardAccountFailed);
        }

        var result = await gateway.ConfirmCardAsync(new CardConfirmationRequest
        {
            EntryToken = entryToken,
            Amount = new Money(0, setup.Currency),
            Mode = CardEntryModes.Save,
            Reference = setup.PublicId.ToString(),
            IdempotencyKey = key.ToString(),
            CustomerToken = await CustomerTokenAsync(setup, account, CancellationToken.None)
        }, CancellationToken.None);

        return await SettleAsync(setup, result, reading: false);
    }

    /// <summary>AF-09: the customer is back from their bank's step; the confirmation is read back (FR-GW-17).</summary>
    public async Task<DataOutput<MethodSetupCommandOutput?>> RefreshAsync(MethodSetup setup)
    {
        if (setup.Saved)
        {
            return Answer(setup, PaymentMethodMessages.Saved);
        }

        if (setup is not { ConfirmationId: { } confirmationId, PaymentAccount: { } account } ||
            gateways.CardGateway(account) is not { } gateway)
        {
            return Answer(setup, setup.ConfirmationId is null ? PaymentMethodMessages.Retrieved
                : PaymentMethodMessages.Processing);
        }

        return await SettleAsync(setup, await gateway.GetCardConfirmationAsync(confirmationId, CancellationToken.None),
            reading: true);
    }

    /// <summary>
    ///     FR-GW-17: the company's MethodSaved or MethodSaveFailed about a card being added here, settled by reading its
    ///     confirmation back; <see langword="null" /> when no setup waits on it.
    /// </summary>
    public async Task<EventApplication?> ApplyAsync(PaymentAccount account, GatewayEvent @event,
        CancellationToken cancellationToken)
    {
        if (@event.Type is not (GatewayEventTypes.MethodSaved or GatewayEventTypes.MethodSaveFailed))
        {
            return null;
        }

        var accountId = account.Id;

        if (await Setups().FirstOrDefaultAsync(x => x.PaymentAccount!.Id == accountId &&
                                                    x.ConfirmationId == @event.ObjectId && x.PaymentMethod == null,
                cancellationToken) is not { } setup)
        {
            return null;
        }

        if (gateways.CardGateway(account) is not { } gateway)
        {
            return EventApplication.Later;
        }

        var read = await gateway.GetCardConfirmationAsync(@event.ObjectId, CancellationToken.None);

        if (read.Outcome == GatewayOutcomes.Unavailable)
        {
            return EventApplication.Later;
        }

        await SettleAsync(setup, read, reading: true);

        return EventApplication.Applied;
    }

    private async Task<DataOutput<MethodSetupCommandOutput?>> SettleAsync(MethodSetup setup,
        GatewayResult<CardConfirmation> result, bool reading)
    {
        switch (result.Outcome)
        {
            // AF-08 (FR-PM-10, BR-55): a card issued in Brazil is never saved to pay in another currency.
            case GatewayOutcomes.Succeeded when result.Value!.Method is { IssuerCountry: "BR" } &&
                                                setup.Currency != "BRL":
                return await DeclineAsync(setup, GatewayErrorCodes.CardCurrencyMismatch);

            case GatewayOutcomes.Succeeded when result.Value!.Method is { } saved:
                return await StoreAsync(setup, saved);

            // The company confirms it later, from its notification or read back (FR-GW-17).
            case GatewayOutcomes.Succeeded:
                setup.AwaitConfirmation(result.Value!.ConfirmationId);
                await setups.UpdateAsync(setup, CancellationToken.None);

                return Answer(setup, PaymentMethodMessages.Processing);

            case GatewayOutcomes.NeedsCustomer:
                setup.AwaitConfirmation(result.Value?.ConfirmationId ?? setup.ConfirmationId!);
                await setups.UpdateAsync(setup, CancellationToken.None);

                return Answer(setup, PaymentMethodMessages.NeedsCustomer, customerAction: result.CustomerAction);

            // AF-02, AF-08: nothing is saved; another card may be tried (FR-GW-15: never the next account).
            case GatewayOutcomes.Declined:
                return await DeclineAsync(setup, result.Code);

            case GatewayOutcomes.Unavailable when reading:
                return Answer(setup, PaymentMethodMessages.Processing);

            // AF-01: the company did not act; the fields come from the next account. A card saved with its outcome unknown
            // charged nothing and is tried again at the same account, never elsewhere (FR-GW-16).
            default:
                if (!result.OutcomeUnknown && setup.PaymentAccount is { } account)
                {
                    setup.AccountFailed(account);
                }

                setup.Release();
                await setups.UpdateAsync(setup, CancellationToken.None);

                return New.WithError(PaymentMethodMessages.CardAccountFailed);
        }
    }

    private async Task<DataOutput<MethodSetupCommandOutput?>> StoreAsync(MethodSetup setup, SavedMethod saved)
    {
        var card = PaymentMethod.Card(setup.Customer, setup.PaymentAccount!, saved.Token, saved.CustomerToken,
            saved.Brand, saved.Last4, saved.ExpiryMonth, saved.ExpiryYear, saved.IssuerCountry, clock.GetUtcNow());

        await transactions.RunAsync(async () =>
        {
            if (!(await methods.CreateAsync(card, CancellationToken.None)).Success)
            {
                return false;
            }

            setup.Save(card);

            return (await setups.UpdateAsync(setup, CancellationToken.None)).Success;
        }, CancellationToken.None);

        return Answer(setup, PaymentMethodMessages.Saved);
    }

    private async Task<DataOutput<MethodSetupCommandOutput?>> DeclineAsync(MethodSetup setup, string? code)
    {
        setup.Release();
        await setups.UpdateAsync(setup, CancellationToken.None);

        return New.WithError(code == GatewayErrorCodes.CardCurrencyMismatch
            ? PaymentMethodMessages.CardCurrencyMismatch
            : PaymentMethodMessages.Declined);
    }

    /// <summary>The company's customer the seller's customer already has at the account, to save the card under.</summary>
    private Task<string?> CustomerTokenAsync(MethodSetup setup, PaymentAccount account,
        CancellationToken cancellationToken)
    {
        var customerId = setup.Customer.Id;
        var accountId = account.Id;

        return methods.Query()
            .Where(x => x.Customer.Id == customerId && x.PaymentAccount.Id == accountId &&
                        x.State == SavedMethodState.Usable)
            .Select(x => x.CompanyCustomerToken).FirstOrDefaultAsync(cancellationToken);
    }

    /// <summary>
    ///     Step 6 (FR-PM-05): the default and an optional backup different from it, each the customer's, chargeable, and
    ///     able to pay in the subscription's currency (AF-05, AF-06, AF-10).
    /// </summary>
    public async Task<DataOutput<SubscriptionMethodsCommandOutput?>> ChooseAsync(Subscription subscription,
        Guid customerId, Guid? defaultMethodId, Guid? backupMethodId, CancellationToken cancellationToken)
    {
        var output = DataOutput<SubscriptionMethodsCommandOutput?>.New;

        if (subscription.State == SubscriptionState.Canceled)
        {
            return output.WithError(PaymentMethodMessages.SubscriptionCanceled);
        }

        if (defaultMethodId is not { } defaultId)
        {
            return output.WithError(PaymentMethodMessages.DefaultRequired);
        }

        if (backupMethodId == defaultId)
        {
            return output.WithError(PaymentMethodMessages.BackupSameAsDefault);
        }

        var chosen = new List<PaymentMethod>();

        foreach (var id in new[] { defaultId, backupMethodId }.OfType<Guid>())
        {
            var method = await methods.Query().Include(x => x.PaymentAccount)
                .FirstOrDefaultAsync(x => x.PublicId == id && x.Customer.PublicId == customerId &&
                                          x.State != SavedMethodState.Removed, cancellationToken);

            if (method is null)
            {
                return output.WithError(PaymentMethodMessages.MethodNotFound);
            }

            if (Refusal(method, subscription.Currency) is { } refusal)
            {
                return output.WithError(refusal);
            }

            chosen.Add(method);
        }

        subscription.UseMethods(chosen[0], chosen.ElementAtOrDefault(1));
        await subscriptions.UpdateAsync(subscription, CancellationToken.None);

        return output.WithData(new SubscriptionMethodsCommandOutput
        {
            DefaultMethod = CustomerMethodView.From(chosen[0]),
            BackupMethod = chosen.ElementAtOrDefault(1) is { } backup ? CustomerMethodView.From(backup) : null
        }).WithMessage(PaymentMethodMessages.MethodsChosen);
    }

    private static string? Refusal(PaymentMethod method, string currency) => method switch
    {
        { Usable: false } => PaymentMethodMessages.MethodUnusable,
        _ when method.OnlyPaysBrl(currency) => PaymentMethodMessages.BrazilianCardForOtherCurrency,
        _ when !method.AccountTakes(currency) => PaymentMethodMessages.MethodCurrencyNotTaken,
        _ => null
    };

    public static DataOutput<MethodSetupCommandOutput?> Answer(MethodSetup setup, string message,
        CardEntryView? cardEntry = null, string? customerAction = null) =>
        New.WithData(new MethodSetupCommandOutput
        {
            Setup = MethodSetupView.From(setup),
            CardEntry = cardEntry,
            CustomerAction = customerAction
        }).WithMessage(message);
}

/// <summary>UC-31 steps 1 and 2.</summary>
public class StartMethodSetupCommandHandler(MethodSetups setups)
    : ICommandHandlerAsync<StartMethodSetupCommand, MethodSetupCommandOutput>
{
    public async Task<DataOutput<MethodSetupCommandOutput?>> HandleAsync(StartMethodSetupCommand command,
        CancellationToken cancellationToken = default) =>
        await setups.SubscriptionAsync(command.CustomerId, command.SubscriptionId, cancellationToken) is { } subscription
            ? await setups.StartAsync(subscription, cancellationToken)
            : DataOutput<MethodSetupCommandOutput?>.New.WithError(PaymentMethodMessages.SubscriptionNotFound);
}

/// <summary>UC-31 AF-01: the card fields again, from the next account.</summary>
public class PrepareSetupCardEntryCommandHandler(MethodSetups setups)
    : ICommandHandlerAsync<PrepareSetupCardEntryCommand, MethodSetupCommandOutput>
{
    public async Task<DataOutput<MethodSetupCommandOutput?>> HandleAsync(PrepareSetupCardEntryCommand command,
        CancellationToken cancellationToken = default) =>
        await setups.SetupAsync(command.CustomerId, command.SetupId, cancellationToken) is { } setup
            ? await setups.PrepareCardEntryAsync(setup, cancellationToken)
            : DataOutput<MethodSetupCommandOutput?>.New.WithError(PaymentMethodMessages.SetupNotFound);
}

/// <summary>UC-31 step 5.</summary>
public class SaveCardCommandHandler(MethodSetups setups) : ICommandHandlerAsync<SaveCardCommand, MethodSetupCommandOutput>
{
    public async Task<DataOutput<MethodSetupCommandOutput?>> HandleAsync(SaveCardCommand command,
        CancellationToken cancellationToken = default) =>
        await setups.SetupAsync(command.CustomerId, command.SetupId, cancellationToken) is { } setup
            ? await setups.SaveAsync(setup, command.EntryToken)
            : DataOutput<MethodSetupCommandOutput?>.New.WithError(PaymentMethodMessages.SetupNotFound);
}

/// <summary>UC-31 AF-09.</summary>
public class RefreshMethodSetupCommandHandler(MethodSetups setups)
    : ICommandHandlerAsync<RefreshMethodSetupCommand, MethodSetupCommandOutput>
{
    public async Task<DataOutput<MethodSetupCommandOutput?>> HandleAsync(RefreshMethodSetupCommand command,
        CancellationToken cancellationToken = default) =>
        await setups.SetupAsync(command.CustomerId, command.SetupId, cancellationToken) is { } setup
            ? await setups.RefreshAsync(setup)
            : DataOutput<MethodSetupCommandOutput?>.New.WithError(PaymentMethodMessages.SetupNotFound);
}

/// <summary>UC-31 step 6.</summary>
public class ChooseSubscriptionMethodsCommandHandler(MethodSetups setups)
    : ICommandHandlerAsync<ChooseSubscriptionMethodsCommand, SubscriptionMethodsCommandOutput>
{
    public async Task<DataOutput<SubscriptionMethodsCommandOutput?>> HandleAsync(
        ChooseSubscriptionMethodsCommand command, CancellationToken cancellationToken = default) =>
        await setups.SubscriptionAsync(command.CustomerId, command.SubscriptionId, cancellationToken) is { } subscription
            ? await setups.ChooseAsync(subscription, command.CustomerId, command.DefaultMethodId,
                command.BackupMethodId, cancellationToken)
            : DataOutput<SubscriptionMethodsCommandOutput?>.New.WithError(PaymentMethodMessages.SubscriptionNotFound);
}
