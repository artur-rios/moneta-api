using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Command.Validation;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Shared.Catalogue;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-17 steps 1 and 2: an Owner or Admin of an active seller prices a product that is not archived, the terms
///     fitting its kind (FR-CT-05, FR-CT-06).
/// </summary>
public class CreatePriceCommandHandler(
    SellerAccess access,
    IAsyncRepository<Product, long> products,
    IAsyncRepository<Price, long> prices,
    IValidator<CreatePriceCommand> validator,
    TimeProvider clock) : ICommandHandlerAsync<CreatePriceCommand, PriceCommandOutput>
{
    public async Task<DataOutput<PriceCommandOutput?>> HandleAsync(CreatePriceCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<PriceCommandOutput?>.New;

        // AF-01, AF-07.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageCatalogue, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        // AF-02, AF-04.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        // AF-06.
        if (await Products.FindAsync(products, allowed.Member!.Seller, command.ProductId, cancellationToken) is not
            { } product)
        {
            return output.WithError(ProductMessages.NotFound);
        }

        if (product.ArchivedAt is not null)
        {
            return output.WithError(PriceMessages.ProductArchived);
        }

        // AF-03.
        var terms = PriceTermsRules.Terms(command);

        if (PriceTermsRules.KindProblem(product.Kind, terms) is { } problem)
        {
            return output.WithError(problem);
        }

        var price = Price.Create(product, terms, command.ActingIdentityId, clock.GetUtcNow());
        var created = await prices.CreateAsync(price, cancellationToken);

        return created.Success
            ? output.WithData(PriceCommandOutput.From(PriceView.From(price))).WithMessage(PriceMessages.Created)
            : output.WithErrors(created.Errors);
    }
}

/// <summary>
///     UC-17 step 3: a price's terms change while no checkout has used it; a used price saved unchanged is fine
///     (FR-CT-07).
/// </summary>
public class UpdatePriceCommandHandler(
    SellerAccess access,
    IAsyncRepository<Price, long> prices,
    IValidator<UpdatePriceCommand> validator,
    TimeProvider clock) : ICommandHandlerAsync<UpdatePriceCommand, PriceCommandOutput>
{
    public async Task<DataOutput<PriceCommandOutput?>> HandleAsync(UpdatePriceCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<PriceCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageCatalogue, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        if (await Prices.FindAsync(prices, allowed.Member!.Seller, command.PriceId, cancellationToken) is not
            { } price)
        {
            return output.WithError(PriceMessages.NotFound);
        }

        var terms = PriceTermsRules.Terms(command);

        if (PriceTermsRules.KindProblem(price.Product.Kind, terms) is { } problem)
        {
            return output.WithError(problem);
        }

        if (terms != price.Terms)
        {
            // AF-05.
            if (price.Frozen)
            {
                return output.WithError(PriceMessages.Used);
            }

            price.Change(terms, command.ActingIdentityId, clock.GetUtcNow());
            var saved = await prices.UpdateAsync(price, cancellationToken);

            if (!saved.Success)
            {
                return output.WithErrors(saved.Errors);
            }
        }

        return output.WithData(PriceCommandOutput.From(PriceView.From(price))).WithMessage(PriceMessages.Saved);
    }
}

/// <summary>
///     UC-17 step 4: the price is left out of new checkouts and its subscriptions continue (FR-CT-08, FR-CT-09);
///     archiving it again changes nothing.
/// </summary>
public class ArchivePriceCommandHandler(
    SellerAccess access,
    IAsyncRepository<Price, long> prices,
    TimeProvider clock) : ICommandHandlerAsync<ArchivePriceCommand, PriceCommandOutput>
{
    public async Task<DataOutput<PriceCommandOutput?>> HandleAsync(ArchivePriceCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<PriceCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageCatalogue, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        if (await Prices.FindAsync(prices, allowed.Member!.Seller, command.PriceId, cancellationToken) is not
            { } price)
        {
            return output.WithError(PriceMessages.NotFound);
        }

        if (price.Archive(command.ActingIdentityId, clock.GetUtcNow()))
        {
            var saved = await prices.UpdateAsync(price, cancellationToken);

            if (!saved.Success)
            {
                return output.WithErrors(saved.Errors);
            }
        }

        return output.WithData(PriceCommandOutput.From(PriceView.From(price))).WithMessage(PriceMessages.Archived);
    }
}

internal static class Prices
{
    /// <summary>The seller's price <paramref name="id" />, with its product and seller for the history.</summary>
    public static Task<Price?> FindAsync(IAsyncRepository<Price, long> prices, Seller seller, Guid id,
        CancellationToken cancellationToken) =>
        prices.Query().Include(x => x.Product).ThenInclude(x => x.Seller)
            .FirstOrDefaultAsync(x => x.PublicId == id && x.Product.Seller.PublicId == seller.PublicId,
                cancellationToken);
}
