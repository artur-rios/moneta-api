using ArturRios.Billing.Gateway;
using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Checkouts;
using ArturRios.Moneta.Shared.Payments;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-31 AF-11 (FR-PM-11): the company reports a saved card updated, such as with a new expiry or number from the
///     card's issuer. The notification names only the card, so Moneta reads it at the company and stores what it holds
///     now; a card the company no longer holds is marked unusable as UC-32 AF-01 does.
/// </summary>
public sealed class MethodUpdates(
    IAsyncRepository<PaymentMethod, long> methods,
    IPaymentGateways gateways,
    MethodRemovals removals)
{
    /// <returns>
    ///     Null when no method of the account has the event's token, or the event is another kind; Later when the
    ///     company cannot be reached or the change cannot be saved, so the company sends it again.
    /// </returns>
    public async Task<EventApplication?> ApplyAsync(PaymentAccount account, GatewayEvent @event,
        CancellationToken cancellationToken)
    {
        if (@event.Type != GatewayEventTypes.MethodUpdated)
        {
            return null;
        }

        var accountId = account.Id;

        if (await methods.Query().Include(x => x.PaymentAccount)
                .FirstOrDefaultAsync(x => x.PaymentAccount.Id == accountId && x.Token == @event.ObjectId,
                    cancellationToken) is not { } method)
        {
            return null;
        }

        // A removed or unusable card is charged no more, whatever its company now holds.
        if (method.State != SavedMethodState.Usable)
        {
            return EventApplication.Applied;
        }

        if (gateways.Gateway(method.PaymentAccount) is not { } gateway)
        {
            return EventApplication.Later;
        }

        var read = await gateway.GetSavedMethodAsync(method.Token, CancellationToken.None);

        switch (read.Outcome)
        {
            case GatewayOutcomes.Succeeded when read.Value is { } card:
                method.UpdateCard(card.Brand, card.Last4, card.ExpiryMonth, card.ExpiryYear, card.IssuerCountry);

                return (await methods.UpdateAsync(method, CancellationToken.None)).Success
                    ? EventApplication.Applied
                    : EventApplication.Later;
            case GatewayOutcomes.Declined:
                return await removals.MarkUnusableAsync(method, cancellationToken);
            default:
                return EventApplication.Later;
        }
    }
}
