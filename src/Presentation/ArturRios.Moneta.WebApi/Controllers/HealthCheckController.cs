using ArturRios.Mediator.Query;
using ArturRios.Moneta.Query.Input;
using ArturRios.Moneta.Query.Output;
using ArturRios.Moneta.Shared.Health;
using ArturRios.Util.WebApi.Security.Attributes;
using Microsoft.AspNetCore.Mvc;

namespace ArturRios.Moneta.WebApi.Controllers;

/// <summary>The public health report's body (Operations &amp; Infrastructure Document §5.2).</summary>
/// <param name="Status"><c>Healthy</c> or <c>Unhealthy</c>.</param>
/// <param name="Checks">The database's and the secrets key's status.</param>
public sealed record HealthCheckResponse(string Status, IReadOnlyDictionary<string, string> Checks);

/// <summary>
///     <c>GET /healthcheck</c>: liveness and readiness, for the container's probe and the reverse proxy. The database
///     answers and the secrets key decrypts a test value, or the API is unhealthy and answers 503.
/// </summary>
/// <remarks>Only the required checks run here; Heimdall's, Hermes' and the scheduler's are <c>/internal/health</c>'s.</remarks>
[Route("healthcheck")]
public class HealthCheckController(QueryMediator queries) : Controller
{
    [HttpGet]
    [Route("")]
    [AllowAnonymous]
    [ProducesResponseType<HealthCheckResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<HealthCheckResponse>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<ActionResult<HealthCheckResponse>> Get()
    {
        var result = await queries.ExecuteQueryAsync<GetHealthReportQuery, HealthReportQueryOutput>(
            new GetHealthReportQuery { IncludeInternal = false }, HttpContext.RequestAborted);

        var report = result.Data!;

        var response = new HealthCheckResponse(
            report.Status,
            report.Checks.ToDictionary(check => check.Name, check => check.Status));

        return StatusCode(
            report.Status == HealthStatuses.Healthy ? StatusCodes.Status200OK : StatusCodes.Status503ServiceUnavailable,
            response);
    }
}
