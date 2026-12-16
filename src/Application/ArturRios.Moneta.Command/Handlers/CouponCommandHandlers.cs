using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Data.Relational.Core.Repositories;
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
///     UC-18 steps 2 and 3: an Owner or Admin of an active seller creates a coupon under a code no other coupon of the
///     seller has, archived ones included, ignoring case (FR-CP-01, FR-CP-02).
/// </summary>
public class CreateCouponCommandHandler(
    SellerAccess access,
    IAsyncRepository<Product, long> products,
    IAsyncRepository<Coupon, long> coupons,
    IValidator<CreateCouponCommand> validator,
    TimeProvider clock) : ICommandHandlerAsync<CreateCouponCommand, CouponCommandOutput>
{
    public async Task<DataOutput<CouponCommandOutput?>> HandleAsync(CreateCouponCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CouponCommandOutput?>.New;

        // AF-01, AF-08.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageCatalogue, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        // AF-03 to AF-05.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        // AF-02.
        var code = Coupon.Normalize(command.Code!);

        if (await coupons.Query().AnyAsync(x => x.Seller.PublicId == command.SellerId && x.NormalizedCode == code,
                cancellationToken))
        {
            return output.WithError(CouponMessages.CodeTaken);
        }

        // AF-06.
        var ids = (command.Products ?? []).Distinct().ToList();
        var found = await products.Query()
            .Where(x => ids.Contains(x.PublicId) && x.Seller.PublicId == command.SellerId)
            .ToListAsync(cancellationToken);
        var unknown = ids.Where(id => found.All(product => product.PublicId != id)).ToList();

        if (unknown.Count > 0)
        {
            return output.WithErrors(unknown.Select(CouponMessages.ProductUnknown));
        }

        var coupon = Coupon.Create(allowed.Member!.Seller, CouponRules.Terms(command),
            ids.Select(id => found.First(product => product.PublicId == id)), command.ActingIdentityId,
            clock.GetUtcNow());
        var created = await coupons.CreateAsync(coupon, cancellationToken);

        if (!created.Success)
        {
            // Another request took the code between the check and here.
            return created.Errors.Contains(RelationalErrors.UniqueViolationMessage)
                ? output.WithError(CouponMessages.CodeTaken)
                : output.WithErrors(created.Errors);
        }

        return output.WithData(new CouponCommandOutput { Coupon = CouponView.From(coupon) })
            .WithMessage(CouponMessages.Created);
    }
}

/// <summary>
///     UC-18 step 4: the coupon cannot be applied anew, and subscriptions using it keep it (FR-CP-03); archiving it
///     again changes nothing (AF-07).
/// </summary>
public class ArchiveCouponCommandHandler(
    SellerAccess access,
    IAsyncRepository<Coupon, long> coupons,
    TimeProvider clock) : ICommandHandlerAsync<ArchiveCouponCommand, CouponCommandOutput>
{
    public async Task<DataOutput<CouponCommandOutput?>> HandleAsync(ArchiveCouponCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CouponCommandOutput?>.New;

        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManageCatalogue, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var coupon = await coupons.Query().Include(x => x.Seller).Include(x => x.Products)
            .FirstOrDefaultAsync(x => x.PublicId == command.CouponId && x.Seller.PublicId == command.SellerId,
                cancellationToken);

        if (coupon is null)
        {
            return output.WithError(CouponMessages.NotFound);
        }

        if (coupon.Archive(command.ActingIdentityId, clock.GetUtcNow()))
        {
            var saved = await coupons.UpdateAsync(coupon, cancellationToken);

            if (!saved.Success)
            {
                return output.WithErrors(saved.Errors);
            }
        }

        return output.WithData(new CouponCommandOutput { Coupon = CouponView.From(coupon) })
            .WithMessage(CouponMessages.Archived);
    }
}
