using ArturRios.Data.Relational.Core.Configuration;
using Microsoft.EntityFrameworkCore;

namespace ArturRios.Moneta.Data.Configuration;

/// <summary>
///     Moneta's database (System Requirements Document §4): PostgreSQL, with snake_case names (Technology Stack
///     Document §5). Each use case adds the entities it needs and their migration; the foundation adds none.
/// </summary>
/// <remarks>
///     Sensitive data logging and detailed errors are never turned on: the rows will hold what IR-27 forbids logging,
///     and a parameter value in a log line is a logged value.
/// </remarks>
public class AppDbContext(DbContextOptions options) : BaseDbContext(options)
{
    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder) =>
        optionsBuilder.UseSnakeCaseNamingConvention();
}
