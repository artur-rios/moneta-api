using ArturRios.Mediator.Query;
using ArturRios.Moneta.Shared.Reports;

namespace ArturRios.Moneta.Query.Input;

/// <summary>A report over the days <see cref="From" /> to <see cref="To" />, both included, in UTC.</summary>
public abstract class ReportQuery : BaseQuery
{
    public Guid SellerId { get; set; }

    public Guid IdentityId { get; set; }

    public DateOnly? From { get; set; }

    public DateOnly? To { get; set; }
}

/// <summary><c>GET /api/sellers/{sellerId}/reports/charged</c> (UC-43 step 2): by default the last 30 days, by day.</summary>
public class ChargedReportQuery : ReportQuery
{
    public ReportGrouping By { get; set; } = ReportGrouping.Day;
}

/// <summary><c>GET /api/sellers/{sellerId}/reports/failures</c> (UC-43 step 3): by default the last 30 days.</summary>
public class FailuresReportQuery : ReportQuery;

/// <summary><c>GET /api/sellers/{sellerId}/reports/due</c> (UC-43 step 4): by default today and the next 29 days.</summary>
public class DueReportQuery : ReportQuery;
