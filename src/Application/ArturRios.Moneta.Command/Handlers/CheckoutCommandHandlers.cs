using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Apps;
using ArturRios.Moneta.Shared.Links;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Output;
using FluentValidation;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-19 steps 3 to 7: an app opens a checkout for one of its seller's prices (FR-CK-01 – FR-CK-05). Everything it
///     names is looked up in the key's seller only, and another seller's record is answered as unknown (FR-AU-06,
///     FR-AU-07). A customer given by email is resolved when the checkout is paid (FR-CK-22).
/// </summary>
public class OpenCheckoutCommandHandler(
    AppAccess access,
    IAsyncRepository<Checkout, long> checkouts,
    IAsyncReadOnlyRepository<Price, long> prices,
    IAsyncReadOnlyRepository<Coupon, long> coupons,
    IAsyncReadOnlyRepository<Customer, long> customers,
    IValidator<OpenCheckoutCommand> validator,
    IUiLinks links,
    TimeProvider clock) : ICommandHandlerAsync<OpenCheckoutCommand, CheckoutCommandOutput>
{
    public async Task<DataOutput<CheckoutCommandOutput?>> HandleAsync(OpenCheckoutCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<CheckoutCommandOutput?>.New;

        // Steps 3 and 4, AF-01, AF-02.
        var allowed = await access.CheckAsync(command.IntegrationId, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var integration = allowed.Integration!;
        var sellerId = integration.Seller.PublicId;

        // AF-05 (below 1), AF-08, AF-11.
        var validation = await validator.ValidateAsync(command, cancellationToken);

        if (!validation.IsValid)
        {
            return output.WithErrors(validation.Errors.Select(failure => failure.ErrorMessage));
        }

        // Step 5. AF-03.
        var price = await prices.Query().Include(x => x.Product).ThenInclude(x => x.Seller)
            .FirstOrDefaultAsync(x => x.PublicId == command.PriceId && x.Product.Seller.PublicId == sellerId,
                cancellationToken);

        if (price is null)
        {
            return output.WithError(CheckoutMessages.PriceNotFound);
        }

        // AF-04 (FR-CK-04, FR-CT-09).
        if (price.Product.ArchivedAt is not null)
        {
            return output.WithError(CheckoutMessages.ProductArchived);
        }

        if (price.ArchivedAt is not null)
        {
            return output.WithError(CheckoutMessages.PriceArchived);
        }

        // AF-05 (FR-CK-03).
        var quantity = command.Quantity ?? 1;

        if (quantity > 1 && !price.PerSeat)
        {
            return output.WithError(CheckoutMessages.QuantityNotPerSeat);
        }

        var now = clock.GetUtcNow();
        Coupon? coupon = null;

        // AF-06 (FR-CP-04).
        if (!string.IsNullOrWhiteSpace(command.CouponCode))
        {
            var code = Coupon.Normalize(command.CouponCode);
            coupon = await coupons.Query().Include(x => x.Products)
                .FirstOrDefaultAsync(x => x.Seller.PublicId == sellerId && x.NormalizedCode == code,
                    cancellationToken);

            if (coupon is null)
            {
                return output.WithError(CheckoutMessages.CouponUnknown);
            }

            if (coupon.RefusalFor(price, now) is { } refusal)
            {
                return output.WithError(refusal switch
                {
                    CouponRefusal.Archived => CheckoutMessages.CouponArchived,
                    CouponRefusal.Expired => CheckoutMessages.CouponExpired,
                    CouponRefusal.UsedUp => CheckoutMessages.CouponUsedUp,
                    CouponRefusal.NotForProduct => CheckoutMessages.CouponNotForProduct,
                    _ => CheckoutMessages.CouponCurrency
                });
            }
        }

        // Step 6. AF-07.
        Customer? customer = null;

        if (command.CustomerId is { } customerId)
        {
            customer = await customers.Query()
                .FirstOrDefaultAsync(x => x.PublicId == customerId && x.Seller.PublicId == sellerId &&
                                          x.DeletedAt == null, cancellationToken);

            if (customer is null)
            {
                return output.WithError(CheckoutMessages.CustomerNotFound);
            }
        }

        // Step 7.
        var checkout = Checkout.Open(integration, new CheckoutTerms(price, quantity, coupon, customer,
                command.Email?.Trim(), command.Reference, command.Metadata ?? [], command.SuccessUrl!,
                command.CancelUrl!, command.ExpiresAt ?? now + Checkout.MaxLifetime),
            now);
        var created = await checkouts.CreateAsync(checkout, cancellationToken);

        if (!created.Success)
        {
            return output.WithErrors(created.Errors);
        }

        return output.WithData(new CheckoutCommandOutput
        {
            Checkout = AppCheckoutView.From(checkout, links.Checkout(checkout.PublicId))
        })
            .WithMessage(CheckoutMessages.Opened);
    }
}
