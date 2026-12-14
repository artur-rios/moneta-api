using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Data;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-25: a checkout expires or is canceled, its open bill is void, and the seller's apps are told in the same save
///     (FR-EV-01, FR-EV-05). There is no open Pix charge to cancel in the first release, which takes cards only.
/// </summary>
public sealed class CheckoutEndings(
    IAsyncRepository<Checkout, long> checkouts,
    IEventRecorder events,
    IUiLinks links,
    ITransactions transactions)
{
    /// <returns><see langword="false" /> when another change to the checkout was saved first.</returns>
    public Task<bool> EndAsync(Checkout checkout, CheckoutState state) =>
        transactions.RunAsync(async () =>
        {
            if (state == CheckoutState.Expired)
            {
                checkout.Expire();
            }
            else
            {
                checkout.Cancel();
            }

            await events.RecordAsync(checkout.Seller,
                state == CheckoutState.Expired ? EventTypes.CheckoutExpired : EventTypes.CheckoutCanceled,
                View(checkout), CancellationToken.None);

            return (await checkouts.UpdateAsync(checkout, CancellationToken.None)).Success;
        }, CancellationToken.None);

    public AppCheckoutView View(Checkout checkout) => AppCheckoutView.From(checkout, links.Checkout(checkout.PublicId));
}

/// <summary>UC-25 cancellation by the app (FR-CK-29), on a checkout of the key's seller only (FR-AU-06).</summary>
public class CancelCheckoutCommandHandler(
    AppAccess access,
    CheckoutPages pages,
    CheckoutEndings endings,
    TimeProvider clock) : ICommandHandlerAsync<CancelCheckoutCommand, CheckoutCommandOutput>
{
    public async Task<DataOutput<CheckoutCommandOutput?>> HandleAsync(CancelCheckoutCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CheckoutCommandOutput?>.New;

        // Step 2, AF-01.
        var allowed = await access.CheckAsync(command.IntegrationId, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var sellerId = allowed.Integration!.Seller.PublicId;

        // AF-02.
        var checkout = await pages.FindAsync(x => x.PublicId == command.CheckoutId && x.Seller.PublicId == sellerId,
            cancellationToken);

        if (checkout is null)
        {
            return output.WithError(CheckoutMessages.CheckoutNotFound);
        }

        // AF-03.
        if (!checkout.CanCancel(clock.GetUtcNow()))
        {
            return output.WithError(CheckoutMessages.NotOpen);
        }

        // Step 3.
        if (!await endings.EndAsync(checkout, CheckoutState.Canceled))
        {
            return output.WithError(CheckoutMessages.ChangedMeanwhile);
        }

        // Step 4.
        return output.WithData(new CheckoutCommandOutput
        {
            Checkout = endings.View(checkout)
        })
            .WithMessage(CheckoutMessages.Canceled);
    }
}
