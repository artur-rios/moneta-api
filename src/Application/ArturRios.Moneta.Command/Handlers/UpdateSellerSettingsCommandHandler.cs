using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using FluentValidation;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-07 steps 2 to 5: an Owner or Admin of an active seller saves its settings (FR-ST-01 to FR-ST-07), each field
///     validated, recorded in the change history.
/// </summary>
public class UpdateSellerSettingsCommandHandler(
    SellerAccess access,
    IAsyncRepository<Seller, long> sellers,
    IValidator<UpdateSellerSettingsCommand> validator,
    TimeProvider clock) : ICommandHandlerAsync<UpdateSellerSettingsCommand, SellerSettingsCommandOutput>
{
    public async Task<DataOutput<SellerSettingsCommandOutput?>> HandleAsync(UpdateSellerSettingsCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<SellerSettingsCommandOutput?>.New;

        // Step 3, AF-01, AF-06.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageSettings, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        // Step 4, AF-02, AF-04, AF-05.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        var seller = allowed.Member!.Seller;

        // AF-03.
        if (seller.InvoicesOn && string.IsNullOrWhiteSpace(command.TaxNumber))
        {
            return output.WithError(SellerSettingsMessages.TaxNumberNeededForInvoices);
        }

        // Step 5.
        var changed = seller.ChangeSettings(new SellerSettings(command.Name!, command.Country!, command.TaxNumber,
            command.SuspensionDays!.Value, command.RetentionYears!.Value, command.CustomerCouponCodes!.Value),
            command.ActingIdentityId, clock.GetUtcNow());

        if (changed)
        {
            var saved = await sellers.UpdateAsync(seller, cancellationToken);

            if (!saved.Success)
            {
                return output.WithErrors(saved.Errors);
            }
        }

        return output.WithData(SellerSettingsCommandOutput.From(seller)).WithMessage(SellerSettingsMessages.Saved);
    }
}
