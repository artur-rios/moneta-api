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

/// <summary>UC-16 step 2: an Owner or Admin of an active seller creates a product, a plan or a one-off (FR-CT-01).</summary>
public class CreateProductCommandHandler(
    SellerAccess access,
    IAsyncRepository<Product, long> products,
    IValidator<CreateProductCommand> validator,
    TimeProvider clock) : ICommandHandlerAsync<CreateProductCommand, ProductCommandOutput>
{
    public async Task<DataOutput<ProductCommandOutput?>> HandleAsync(CreateProductCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ProductCommandOutput?>.New;

        // AF-01, AF-07.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageCatalogue, cancellationToken);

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

        var product = Product.Create(allowed.Member!.Seller, command.Name!, command.Description,
            ProductKinds.Parse(command.Kind)!.Value, command.ActingIdentityId, clock.GetUtcNow());
        var created = await products.CreateAsync(product, cancellationToken);

        return created.Success
            ? output.WithData(ProductCommandOutput.From(ProductView.From(product))).WithMessage(ProductMessages.Created)
            : output.WithErrors(created.Errors);
    }
}

/// <summary>UC-16 step 3: the product's name and description change; its kind never does (FR-CT-02, FR-CT-03).</summary>
public class UpdateProductCommandHandler(
    SellerAccess access,
    IAsyncRepository<Product, long> products,
    IValidator<UpdateProductCommand> validator,
    TimeProvider clock) : ICommandHandlerAsync<UpdateProductCommand, ProductCommandOutput>
{
    public async Task<DataOutput<ProductCommandOutput?>> HandleAsync(UpdateProductCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ProductCommandOutput?>.New;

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

        // AF-04.
        if (await Products.FindAsync(products, allowed.Member!.Seller, command.ProductId, cancellationToken) is not
            { } product)
        {
            return output.WithError(ProductMessages.NotFound);
        }

        // AF-03.
        if (command.Kind is not null && ProductKinds.Parse(command.Kind) != product.Kind)
        {
            return output.WithError(ProductMessages.KindUnchangeable);
        }

        if (product.Change(command.Name!, command.Description, command.ActingIdentityId, clock.GetUtcNow()))
        {
            var saved = await products.UpdateAsync(product, cancellationToken);

            if (!saved.Success)
            {
                return output.WithErrors(saved.Errors);
            }
        }

        return output.WithData(ProductCommandOutput.From(ProductView.From(product))).WithMessage(ProductMessages.Saved);
    }
}

/// <summary>
///     UC-16 step 4: the product is left out of new checkouts, and its subscriptions continue (FR-CT-04, FR-CT-09);
///     archiving it again changes nothing (AF-05).
/// </summary>
public class ArchiveProductCommandHandler(
    SellerAccess access,
    IAsyncRepository<Product, long> products,
    TimeProvider clock) : ICommandHandlerAsync<ArchiveProductCommand, ProductCommandOutput>
{
    public async Task<DataOutput<ProductCommandOutput?>> HandleAsync(ArchiveProductCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ProductCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageCatalogue, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        if (await Products.FindAsync(products, allowed.Member!.Seller, command.ProductId, cancellationToken) is not
            { } product)
        {
            return output.WithError(ProductMessages.NotFound);
        }

        if (product.Archive(command.ActingIdentityId, clock.GetUtcNow()))
        {
            var saved = await products.UpdateAsync(product, cancellationToken);

            if (!saved.Success)
            {
                return output.WithErrors(saved.Errors);
            }
        }

        return output.WithData(ProductCommandOutput.From(ProductView.From(product)))
            .WithMessage(ProductMessages.Archived);
    }
}

internal static class Products
{
    /// <summary>The seller's product <paramref name="id" />, archived or not, with its seller for the history.</summary>
    public static Task<Product?> FindAsync(IAsyncRepository<Product, long> products, Seller seller, Guid id,
        CancellationToken cancellationToken) =>
        products.Query().Include(x => x.Seller)
            .FirstOrDefaultAsync(x => x.PublicId == id && x.Seller.PublicId == seller.PublicId, cancellationToken);
}
