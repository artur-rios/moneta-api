using System.Text.Json.Serialization;
using ArturRios.Moneta.Domain.Enums;

namespace ArturRios.Moneta.Shared.Reports;

/// <summary>How the charged report groups its figures (FR-RP-01).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ReportGrouping>))]
public enum ReportGrouping
{
    Day,
    Month
}

/// <summary>One day's or month's figures, in minor units; <see cref="Period" /> is the day, or the month's first day.</summary>
public sealed record ChargedRow(DateOnly Period, long Charged, long Refunded, long Kept);

/// <summary>A currency's figures over the report's period, and by day or month.</summary>
public sealed record ChargedCurrency(string Currency, long Charged, long Refunded, long Kept,
    IReadOnlyList<ChargedRow> Rows);

/// <summary>UC-43 step 2: what was charged, refunded and kept, per currency, from and to the days given (UTC).</summary>
public sealed record ChargedReport(DateOnly From, DateOnly To, ReportGrouping By,
    IReadOnlyList<ChargedCurrency> Currencies);

/// <summary>A payment that failed.</summary>
public sealed record FailedPaymentRow(
    Guid PaymentId,
    Guid BillId,
    Guid CustomerId,
    string? CustomerName,
    string? CustomerEmail,
    string Currency,
    long Amount,
    PaymentFailureKind? FailureKind,
    DateTimeOffset CreatedAt);

/// <summary>A PastDue or Suspended subscription.</summary>
public sealed record TroubledSubscriptionRow(
    Guid SubscriptionId,
    Guid CustomerId,
    string? CustomerName,
    string? CustomerEmail,
    string ProductName,
    SubscriptionState State,
    string Currency,
    DateTimeOffset CurrentPeriodEnd,
    DateTimeOffset? SuspendedAt);

/// <summary>UC-43 step 3: the payments that failed in the period, and the subscriptions PastDue or Suspended now.</summary>
public sealed record FailuresReport(DateOnly From, DateOnly To, IReadOnlyList<FailedPaymentRow> FailedPayments,
    IReadOnlyList<TroubledSubscriptionRow> Subscriptions);

/// <summary>An open bill due in the period.</summary>
public sealed record DueBillRow(
    Guid BillId,
    Guid CustomerId,
    string? CustomerName,
    string? CustomerEmail,
    string Currency,
    long Total,
    DateTimeOffset DueAt);

/// <summary>A subscription that renews in the period, for what it will charge.</summary>
public sealed record DueRenewalRow(
    Guid SubscriptionId,
    Guid CustomerId,
    string? CustomerName,
    string? CustomerEmail,
    string ProductName,
    string Currency,
    long Amount,
    DateTimeOffset RenewsAt);

/// <summary>What a currency has due: the open bills, the renewals, and both.</summary>
public sealed record DueCurrency(string Currency, long OpenBills, long Renewals, long Total);

/// <summary>UC-43 step 4: what is due in the period, per currency.</summary>
public sealed record DueReport(DateOnly From, DateOnly To, IReadOnlyList<DueCurrency> Currencies,
    IReadOnlyList<DueBillRow> Bills, IReadOnlyList<DueRenewalRow> Renewals);
