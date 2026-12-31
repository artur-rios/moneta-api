using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-11 steps 2 and 3: an Owner of an active seller turns manual Pix on with the seller's Pix key and the
///     receiver's name and city (FR-PA-14), or changes them while it is on. The seller's one row is made the first
///     time, and changed from then on.
/// </summary>
public class TurnManualPixOnCommandHandler(
    SellerAccess access,
    IAsyncRepository<ManualPix, long> manualPixes,
    IValidator<TurnManualPixOnCommand> validator,
    TimeProvider clock) : ICommandHandlerAsync<TurnManualPixOnCommand, ManualPixCommandOutput>
{
    public async Task<DataOutput<ManualPixCommandOutput?>> HandleAsync(TurnManualPixOnCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ManualPixCommandOutput?>.New;

        // Step 3, AF-01, AF-04.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageManualPixAndInvoices, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        // AF-02.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var seller = allowed.Member!.Seller;
        var manualPix = await ManualPixes.FindAsync(manualPixes, seller, cancellationToken);

        if (manualPix is null)
        {
            manualPix = ManualPix.TurnOnFor(seller, command.PixKey!, command.ReceiverName!, command.ReceiverCity!,
                command.ActingIdentityId, clock.GetUtcNow());

            var created = await manualPixes.CreateAsync(manualPix, cancellationToken);

            if (!created.Success)
            {
                return output.WithErrors(created.Errors);
            }
        }
        else if (manualPix.TurnOn(command.PixKey!, command.ReceiverName!, command.ReceiverCity!,
                     command.ActingIdentityId, clock.GetUtcNow()))
        {
            var saved = await manualPixes.UpdateAsync(manualPix, cancellationToken);

            if (!saved.Success)
            {
                return output.WithErrors(saved.Errors);
            }
        }

        return output.WithData(ManualPixCommandOutput.From(manualPix)).WithMessage(ManualPixMessages.TurnedOn);
    }
}

/// <summary>
///     UC-11 step 4: an Owner of an active seller turns manual Pix off. Only its on state changes: the row, with its
///     key, name and city, stays, and so does every payment made by manual Pix, which belongs to the seller and its
///     checkout and never refers to this row (AF-03). Off already, or never turned on, it is answered as it is and
///     nothing is recorded.
/// </summary>
public class TurnManualPixOffCommandHandler(
    SellerAccess access,
    IAsyncRepository<ManualPix, long> manualPixes,
    TimeProvider clock) : ICommandHandlerAsync<TurnManualPixOffCommand, ManualPixCommandOutput>
{
    public async Task<DataOutput<ManualPixCommandOutput?>> HandleAsync(TurnManualPixOffCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ManualPixCommandOutput?>.New;

        // AF-01, AF-04.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageManualPixAndInvoices, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var manualPix = await ManualPixes.FindAsync(manualPixes, allowed.Member!.Seller, cancellationToken);

        if (manualPix is not null && manualPix.TurnOff(command.ActingIdentityId, clock.GetUtcNow()))
        {
            var saved = await manualPixes.UpdateAsync(manualPix, cancellationToken);

            if (!saved.Success)
            {
                return output.WithErrors(saved.Errors);
            }
        }

        return output.WithData(ManualPixCommandOutput.From(manualPix)).WithMessage(ManualPixMessages.TurnedOff);
    }
}

internal static class ManualPixes
{
    /// <summary>The seller's manual Pix, with its seller, whose change history it writes to; null when it never had one.</summary>
    public static Task<ManualPix?> FindAsync(IAsyncRepository<ManualPix, long> manualPixes, Seller seller,
        CancellationToken cancellationToken) =>
        manualPixes.Query().Include(x => x.Seller)
            .FirstOrDefaultAsync(x => x.Seller.PublicId == seller.PublicId, cancellationToken);
}
