using ArturRios.Data.Relational.Core.Interfaces;
using ArturRios.Mediator.Query.Interfaces;
using ArturRios.Moneta.Domain.Entities;
using ArturRios.Moneta.Domain.Enums;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Reports;
using ArturRios.Moneta.Shared.Sellers;
using ArturRios.Output;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Query.Handlers;

/// <summary>The period a report covers: the days asked for, or its default; days are UTC.</summary>
internal static class ReportPeriods
{
    /// <summary>The period, or null when it ends before it starts (AF-02).</summary>
    public static (DateOnly From, DateOnly To)? Resolve(ReportQuery query, DateOnly defaultFrom, DateOnly defaultTo)
    {
        var from = query.From ?? (query.To is { } to ? to.AddDays(defaultFrom.DayNumber - defaultTo.DayNumber) : defaultFrom);
        var until = query.To ?? (query.From is { } start ? start.AddDays(defaultTo.DayNumber - defaultFrom.DayNumber) : defaultTo);

        return until < from ? null : (from, until);
    }

    public static DateOnly Today(TimeProvider clock) => DateOnly.FromDateTime(clock.GetUtcNow().UtcDateTime);

    public static DateTimeOffset Start(DateOnly day) => new(day.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    /// <summary>The instant after the period's last day.</summary>
    public static DateTimeOffset End(DateOnly day) => Start(day.AddDays(1));

    public static DateOnly Day(DateTimeOffset at) => DateOnly.FromDateTime(at.UtcDateTime);
}

/// <summary>
///     UC-43 step 2 (FR-RP-01): what was charged, refunded and kept, per currency, by day or by month. A payment counts on
///     the day it succeeded, a refund on the day it did; kept is charged less refunded. Every member may see it.
/// </summary>
public class ChargedReportQueryHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<Payment, long> payments,
    IAsyncReadOnlyRepository<Refund, long> refunds,
    TimeProvider clock)
    : IQueryHandlerAsync<ChargedReportQuery, ChargedReportQueryOutput>
{
    public async Task<DataOutput<ChargedReportQueryOutput?>> HandleAsync(ChargedReportQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<ChargedReportQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var today = ReportPeriods.Today(clock);

        if (ReportPeriods.Resolve(query, today.AddDays(-29), today) is not var (from, to))
        {
            return output.WithError(ReportMessages.PeriodInvalid);
        }

        var sellerId = query.SellerId;
        var start = ReportPeriods.Start(from);
        var end = ReportPeriods.End(to);
        var charged = await payments.Query().AsNoTracking()
            .Where(x => x.Bill.Seller.PublicId == sellerId && x.State == PaymentState.Succeeded &&
                        x.SettledAt >= start && x.SettledAt < end)
            .Select(x => new { x.Bill.Currency, x.Amount, At = x.SettledAt!.Value })
            .ToListAsync(cancellationToken);
        var refunded = await refunds.Query().AsNoTracking()
            .Where(x => x.Payment.Bill.Seller.PublicId == sellerId && x.State == RefundState.Succeeded &&
                        x.SettledAt >= start && x.SettledAt < end)
            .Select(x => new { x.Payment.Bill.Currency, x.Amount, At = x.SettledAt!.Value })
            .ToListAsync(cancellationToken);

        var entries = charged.Select(x => (x.Currency, Period: Period(x.At, query.By), Charged: x.Amount, Refunded: 0L))
            .Concat(refunded.Select(x => (x.Currency, Period: Period(x.At, query.By), Charged: 0L, Refunded: x.Amount)));
        var currencies = entries.GroupBy(x => x.Currency).OrderBy(x => x.Key, StringComparer.Ordinal)
            .Select(currency =>
            {
                var rows = currency.GroupBy(x => x.Period).OrderBy(x => x.Key)
                    .Select(day => Row(day.Key, day.Sum(x => x.Charged), day.Sum(x => x.Refunded))).ToList();

                return new ChargedCurrency(currency.Key, rows.Sum(x => x.Charged), rows.Sum(x => x.Refunded),
                    rows.Sum(x => x.Kept), rows);
            }).ToList();

        return output.WithData(new ChargedReportQueryOutput
        {
            Report = new ChargedReport(from, to, query.By, currencies)
        })
            .WithMessage(ReportMessages.ChargedRetrieved);
    }

    private static ChargedRow Row(DateOnly period, long charged, long refunded) =>
        new(period, charged, refunded, charged - refunded);

    private static DateOnly Period(DateTimeOffset at, ReportGrouping by)
    {
        var day = ReportPeriods.Day(at);

        return by == ReportGrouping.Month ? new DateOnly(day.Year, day.Month, 1) : day;
    }
}

/// <summary>
///     UC-43 step 3 (FR-RP-02): the payments that failed in the period, newest first, at most <see cref="Limit" />, and
///     the subscriptions PastDue or Suspended now, the longest troubled first.
/// </summary>
public class FailuresReportQueryHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<Payment, long> payments,
    IAsyncReadOnlyRepository<Subscription, long> subscriptions,
    TimeProvider clock)
    : IQueryHandlerAsync<FailuresReportQuery, FailuresReportQueryOutput>
{
    public const int Limit = 200;

    public async Task<DataOutput<FailuresReportQueryOutput?>> HandleAsync(FailuresReportQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<FailuresReportQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var today = ReportPeriods.Today(clock);

        if (ReportPeriods.Resolve(query, today.AddDays(-29), today) is not var (from, to))
        {
            return output.WithError(ReportMessages.PeriodInvalid);
        }

        var sellerId = query.SellerId;
        var start = ReportPeriods.Start(from);
        var end = ReportPeriods.End(to);
        var failed = await payments.Query().AsNoTracking()
            .Where(x => x.Bill.Seller.PublicId == sellerId && x.State == PaymentState.Failed &&
                        x.CreatedAt >= start && x.CreatedAt < end)
            .OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(Limit)
            .Select(x => new FailedPaymentRow(x.PublicId, x.Bill.PublicId, x.Bill.Customer.PublicId,
                x.Bill.Customer.Name, x.Bill.Customer.Email, x.Bill.Currency, x.Amount, x.FailureKind, x.CreatedAt))
            .ToListAsync(cancellationToken);
        var troubled = await subscriptions.Query().AsNoTracking()
            .Where(x => x.Seller.PublicId == sellerId &&
                        (x.State == SubscriptionState.PastDue || x.State == SubscriptionState.Suspended))
            .OrderBy(x => x.State == SubscriptionState.Suspended ? 0 : 1).ThenBy(x => x.CurrentPeriodStart)
            .ThenBy(x => x.Id)
            .Select(x => new TroubledSubscriptionRow(x.PublicId, x.Customer.PublicId, x.Customer.Name,
                x.Customer.Email, x.Price.Product.Name, x.State, x.Currency, x.CurrentPeriodEnd, x.SuspendedAt))
            .ToListAsync(cancellationToken);

        return output.WithData(new FailuresReportQueryOutput
        {
            Report = new FailuresReport(from, to, failed, troubled)
        })
            .WithMessage(ReportMessages.FailuresRetrieved);
    }
}

/// <summary>
///     UC-43 step 4 (FR-RP-03): what is due in the period, per currency: the open bills due in it, and the renewals of
///     the Trialing and Active subscriptions not canceling, for what they will charge at their terms then.
/// </summary>
public class DueReportQueryHandler(
    SellerAccess access,
    IAsyncReadOnlyRepository<Bill, long> bills,
    IAsyncReadOnlyRepository<Subscription, long> subscriptions,
    TimeProvider clock)
    : IQueryHandlerAsync<DueReportQuery, DueReportQueryOutput>
{
    public async Task<DataOutput<DueReportQueryOutput?>> HandleAsync(DueReportQuery query,
        CancellationToken cancellationToken = default)
    {
        var output = DataOutput<DueReportQueryOutput?>.New;
        var allowed = await access.CheckAsync(query.SellerId, query.IdentityId, SellerPermission.Read,
            cancellationToken);

        if (!allowed.Allowed)
        {
            return output.WithErrors(allowed.Errors);
        }

        var today = ReportPeriods.Today(clock);

        if (ReportPeriods.Resolve(query, today, today.AddDays(29)) is not var (from, to))
        {
            return output.WithError(ReportMessages.PeriodInvalid);
        }

        var sellerId = query.SellerId;
        var start = ReportPeriods.Start(from);
        var end = ReportPeriods.End(to);
        var open = await bills.Query().AsNoTracking()
            .Where(x => x.Seller.PublicId == sellerId && x.State == BillState.Open && x.DueAt >= start &&
                        x.DueAt < end)
            .OrderBy(x => x.DueAt).ThenBy(x => x.Id)
            .Select(x => new DueBillRow(x.PublicId, x.Customer.PublicId, x.Customer.Name, x.Customer.Email, x.Currency,
                x.Total, x.DueAt))
            .ToListAsync(cancellationToken);
        var renewing = await subscriptions.Query().AsNoTracking()
            .Include(x => x.Customer)
            .Include(x => x.Price).ThenInclude(x => x.Product)
            .Include(x => x.ScheduledPrice).ThenInclude(x => x!.Product)
            .Include(x => x.Coupon)
            .Where(x => x.Seller.PublicId == sellerId &&
                        (x.State == SubscriptionState.Trialing || x.State == SubscriptionState.Active) &&
                        !x.CancelAtPeriodEnd && x.CurrentPeriodEnd >= start && x.CurrentPeriodEnd < end)
            .OrderBy(x => x.CurrentPeriodEnd).ThenBy(x => x.Id)
            .ToListAsync(cancellationToken);
        var renewals = renewing
            .Select(x => new DueRenewalRow(x.PublicId, x.Customer.PublicId, x.Customer.Name, x.Customer.Email,
                (x.ScheduledPrice ?? x.Price).Product.Name, x.Currency, x.NextTotal() ?? 0, x.CurrentPeriodEnd))
            .ToList();
        var currencies = open.Select(x => x.Currency).Concat(renewals.Select(x => x.Currency)).Distinct()
            .Order(StringComparer.Ordinal)
            .Select(currency =>
            {
                var owed = open.Where(x => x.Currency == currency).Sum(x => x.Total);
                var renewed = renewals.Where(x => x.Currency == currency).Sum(x => x.Amount);

                return new DueCurrency(currency, owed, renewed, owed + renewed);
            }).ToList();

        return output.WithData(new DueReportQueryOutput { Report = new DueReport(from, to, currencies, open, renewals) })
            .WithMessage(ReportMessages.DueRetrieved);
    }
}
