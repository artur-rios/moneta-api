using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-03: the platform admin suspends an active seller or reactivates a suspended one (FR-PL-11), and the change goes
///     into the seller's history with who and when, saved with it (FR-RP-06). Moving a seller to the state it is in
///     changes and records nothing (AF-03).
/// </summary>
public class ChangeSellerStateCommandHandler(IAsyncRepository<Seller, long> sellers, TimeProvider clock)
    : ICommandHandlerAsync<ChangeSellerStateCommand, PlatformSellerCommandOutput>
{
    public async Task<DataOutput<PlatformSellerCommandOutput?>> HandleAsync(ChangeSellerStateCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<PlatformSellerCommandOutput?>.New;

        var seller = await sellers.Query().FirstOrDefaultAsync(x => x.PublicId == command.SellerId, cancellationToken);

        if (seller is null)
        {
            return output.WithError(PlatformSellerMessages.NotFound);
        }

        var suspending = command.State == SellerState.Suspended;

        if (!seller.ChangeState(command.State, command.ActingIdentityId, clock.GetUtcNow()))
        {
            return output.WithError(suspending
                ? PlatformSellerMessages.AlreadySuspended
                : PlatformSellerMessages.AlreadyActive);
        }

        var saved = await sellers.UpdateAsync(seller, cancellationToken);

        return saved.Success
            ? output.WithData(PlatformSellerCommandOutput.From(seller))
                .WithMessage(suspending ? PlatformSellerMessages.Suspended : PlatformSellerMessages.Reactivated)
            : output.WithErrors(saved.Errors);
    }
}
