using ArturRios.Mediator.Query;

namespace ArturRios.Moneta.Query.Input;

/// <summary>
///     The API's health (Operations &amp; Infrastructure Document §5): the required checks alone for the public
///     <c>/healthcheck</c>, or every check for <c>/internal/health</c>.
/// </summary>
public class GetHealthReportQuery : BaseQuery
{
    /// <summary>Whether the internal and optional checks (the scheduler, Heimdall, Hermes) run too.</summary>
    public bool IncludeInternal { get; init; }
}
