using ArturRios.Mediator.Query;
using ArturRios.Moneta.Shared.Reports;

namespace ArturRios.Moneta.Query.Output;

public class ChargedReportQueryOutput : QueryOutput
{
    public ChargedReport Report { get; init; } = null!;
}

public class FailuresReportQueryOutput : QueryOutput
{
    public FailuresReport Report { get; init; } = null!;
}

public class DueReportQueryOutput : QueryOutput
{
    public DueReport Report { get; init; } = null!;
}
