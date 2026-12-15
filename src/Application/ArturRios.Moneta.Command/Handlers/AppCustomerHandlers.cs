using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-40, App API steps 1 and 2: the app creates a customer of its key's seller, with an email unique in the seller
///     ignoring case (FR-CU-01) and its own reference, which only the App API sets (FR-CU-02).
/// </summary>
public class CreateAppCustomerCommandHandler(
    AppAccess access,
    IAsyncRepository<Customer, long> customers,
    IValidator<CreateAppCustomerCommand> validator,
    TimeProvider clock) : ICommandHandlerAsync<CreateAppCustomerCommand, AppCustomerCommandOutput>
{
    public async Task<DataOutput<AppCustomerCommandOutput?>> HandleAsync(CreateAppCustomerCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<AppCustomerCommandOutput?>.New;

        // AF-05.
        var allowed = await access.CheckAsync(command.IntegrationId, cancellationToken);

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

        // AF-01.
        var seller = allowed.Integration!.Seller;
        var email = Customer.Normalize(command.Email!);

        if (await customers.Query().AnyAsync(x => x.Seller.PublicId == seller.PublicId &&
                                                  x.NormalizedEmail == email, cancellationToken))
        {
            return output.WithError(AppCustomerMessages.EmailTaken);
        }

        var country = command.BillingCountry!.Trim().ToUpperInvariant();
        var customer = Customer.Create(seller, command.Email!, command.Name!.Trim(), country, command.Reference,
            clock.GetUtcNow(),
            string.IsNullOrWhiteSpace(command.TaxNumber) ? null : TaxNumbers.Normalize(command.TaxNumber, country));

        // The unique index refuses one created meanwhile under the same email (AF-01).
        if (!(await customers.CreateAsync(customer, cancellationToken)).Success)
        {
            return output.WithError(AppCustomerMessages.EmailTaken);
        }

        return output.WithData(new AppCustomerCommandOutput { Customer = AppCustomerView.From(customer) })
            .WithMessage(AppCustomerMessages.Created);
    }
}
