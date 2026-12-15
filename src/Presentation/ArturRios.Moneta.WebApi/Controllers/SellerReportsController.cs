using ArturRios.Mediator.Query;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Messages;
using ArturRios.Moneta.Shared.Reports;
using ArturRios.Moneta.WebApi.AppApi;
using ArturRios.Moneta.WebApi.Security;
using ArturRios.Output;
using ArturRios.Util.WebApi.AspNetCore;
using ArturRios.Util.WebApi.Security.Attributes;
using ArturRios.Util.WebApi.Security.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>
///     UC-43: every member sees the seller's money. Periods are days, both included, in UTC (<c>from</c>, <c>to</c>, as
///     <c>yyyy-MM-dd</c>); one that ends before it starts is 400 (AF-02), and one with nothing in it answers empty figures
///     (AF-03). 404 for a seller the person is not a member of.
/// </summary>
[Route("api/sellers/{sellerId:guid}/reports")]
[RoleRequirement((int)CallerKind.Member, (int)CallerKind.PlatformAdmin)]
public class SellerReportsController(QueryMediator queryMediator) : Controller
{
    private Guid Caller => HttpContext.GetUser<MonetaCaller>()!.Id;

    /// <summary>
    ///     What was charged, refunded and kept, per currency, <c>by</c> <c>Day</c> (the default) or <c>Month</c>; by
    ///     default the last 30 days (FR-RP-01).
    /// </summary>
    [HttpGet("charged")]
    [ProducesResponseType<DataOutput<ChargedReport>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<ChargedReport>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<ChargedReport>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<ChargedReport>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<ChargedReport?>>> Charged(Guid sellerId, [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to, [FromQuery] ReportGrouping by = ReportGrouping.Day) =>
        (await queryMediator.ExecuteQueryAsync<ChargedReportQuery, ChargedReportQueryOutput>(
            new ChargedReportQuery { SellerId = sellerId, IdentityId = Caller, From = from, To = to, By = by },
            HttpContext.RequestAborted))
        .Select(output => output.Report)
        .ToActionResult(statusMap: ReportMessages.StatusCodes);

    /// <summary>
    ///     The payments that failed in the period, newest first, at most 200, and the subscriptions PastDue or Suspended
    ///     now; by default the last 30 days (FR-RP-02).
    /// </summary>
    [HttpGet("failures")]
    [ProducesResponseType<DataOutput<FailuresReport>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<FailuresReport>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<FailuresReport>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<FailuresReport>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<FailuresReport?>>> Failures(Guid sellerId, [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to) =>
        (await queryMediator.ExecuteQueryAsync<FailuresReportQuery, FailuresReportQueryOutput>(
            new FailuresReportQuery { SellerId = sellerId, IdentityId = Caller, From = from, To = to },
            HttpContext.RequestAborted))
        .Select(output => output.Report)
        .ToActionResult(statusMap: ReportMessages.StatusCodes);

    /// <summary>
    ///     What is due in the period, per currency: the open bills due in it and the renewals of the subscriptions not
    ///     canceling, for what they will charge; by default today and the next 29 days (FR-RP-03).
    /// </summary>
    [HttpGet("due")]
    [ProducesResponseType<DataOutput<DueReport>>(StatusCodes.Status200OK)]
    [ProducesResponseType<DataOutput<DueReport>>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<DataOutput<DueReport>>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<DataOutput<DueReport>>(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<DataOutput<DueReport?>>> Due(Guid sellerId, [FromQuery] DateOnly? from,
        [FromQuery] DateOnly? to) =>
        (await queryMediator.ExecuteQueryAsync<DueReportQuery, DueReportQueryOutput>(
            new DueReportQuery { SellerId = sellerId, IdentityId = Caller, From = from, To = to },
            HttpContext.RequestAborted))
        .Select(output => output.Report)
        .ToActionResult(statusMap: ReportMessages.StatusCodes);
}
