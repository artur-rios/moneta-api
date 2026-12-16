using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Command.Interfaces;
using ArturRios.Moneta.Command.Input;
using ArturRios.Moneta.Command.Output;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Payments;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Command.Handlers;

/// <summary>
///     UC-09: an Owner sets, for a method and currency, the order in which checkouts use the payment accounts and fall
///     back along them (FR-PA-09). Each order given must list exactly the active accounts that serve it; those not given
///     stay as they are.
/// </summary>
public class ChangePaymentOrdersCommandHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<PaymentAccount, long> accounts,
    IAsyncReadOnlyRepository<PaymentOrderEntry, long> entries,
    IPaymentOrders orders,
    TimeProvider clock) : ICommandHandlerAsync<ChangePaymentOrdersCommand, PaymentOrdersCommandOutput>
{
    public async Task<DataOutput<PaymentOrdersCommandOutput?>> HandleAsync(ChangePaymentOrdersCommand command,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<PaymentOrdersCommandOutput?>.New;

        // Step 3, AF-01, AF-05.
        var allowed = await access.CheckAsync(command.SellerId, command.ActingIdentityId,
            SellerPermission.ManagePaymentAccounts, cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        if (command.Orders is not { Count: > 0 })
        {
            return output.WithError(PaymentOrderMessages.OrdersRequired);
        }

        var seller = allowed.Member!.Seller;
        var active = await accounts.Query()
            .Where(x => x.Seller.PublicId == seller.PublicId && x.State == PaymentAccountState.Active)
            .ToListAsync(cancellationToken);
        var errors = new List<string>();
        var changes = new List<PaymentOrderChange>();

        foreach (var order in command.Orders)
        {
            var currency = (order.Currency ?? string.Empty).Trim().ToUpperInvariant();

            if (!PaymentOrderView.Released.Contains((order.Method, currency)))
            {
                errors.Add(PaymentOrderMessages.OrderUnknown(order.Method, currency));

                continue;
            }

            if (changes.Any(x => x.Method == order.Method && x.Currency == currency))
            {
                errors.Add(PaymentOrderMessages.OrderRepeated(order.Method, currency));

                continue;
            }

            // AF-02, AF-03.
            var requested = order.Accounts ?? [];

            errors.AddRange(PaymentOrders.Check(order.Method, currency, requested, active)
                .Select(problem => Message(order.Method, currency, problem)));
            changes.Add(new PaymentOrderChange(order.Method, currency, requested));
        }

        if (errors.Count > 0)
        {
            return output.WithErrors(errors);
        }

        var current = PaymentOrderView.From(await entries.Query()
            .Include(x => x.PaymentAccount)
            .Where(x => x.PaymentAccount.Seller.PublicId == seller.PublicId)
            .ToListAsync(cancellationToken));

        // AF-03: an account was connected or removed since the orders were checked.
        if (await orders.ReplaceAsync(seller, changes, command.ActingIdentityId, clock.GetUtcNow(),
                cancellationToken) == PaymentOrderReplacement.Stale)
        {
            return output.WithError(PaymentOrderMessages.Stale);
        }

        return output.WithData(new PaymentOrdersCommandOutput
        {
            Orders =
            [
                .. current.Select(order =>
                    changes.FirstOrDefault(x => x.Method == order.Method && x.Currency == order.Currency) is { } change
                        ? order with
                        {
                            Accounts =
                            [
                                .. change.Accounts.Select(id => active.Single(x => x.PublicId == id))
                                    .Select(x => new PaymentOrderAccountView(x.PublicId, x.Company))
                            ]
                        }
                        : order)
            ]
        }).WithMessage(PaymentOrderMessages.Saved);
    }

    private static string Message(PaymentMethodKind method, string currency, PaymentOrderProblem problem) =>
        problem.Kind switch
        {
            PaymentOrderProblemKind.Repeated => PaymentOrderMessages.AccountRepeated(method, currency,
                problem.Company ?? problem.AccountId.ToString()),
            PaymentOrderProblemKind.Unknown => PaymentOrderMessages.AccountUnknown(method, currency, problem.AccountId),
            PaymentOrderProblemKind.CannotServe => PaymentOrderMessages.AccountCannotServe(method, currency,
                problem.Company!),
            _ => PaymentOrderMessages.AccountLeftOut(method, currency, problem.Company!)
        };
}
