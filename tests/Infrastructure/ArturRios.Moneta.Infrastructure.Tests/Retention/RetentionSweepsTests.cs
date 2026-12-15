using ArturRios.Moneta.Infrastructure.Retention;
using ArturRios.Util.Test.Attributes;

namespace ArturRios.Moneta.Infrastructure.Tests.Retention;

public class RetentionSweepsTests
{
    private static readonly DateTimeOffset s_now = new(2027, 1, 1, 0, 5, 0, TimeSpan.Zero);

    [UnitFact]
    public void GivenNoSweepYet_WhenAsked_ThenOneIsDue() => Assert.True(new RetentionSweeps().Due(s_now));

    [UnitFact]
    public void GivenASweepToday_WhenAskedLaterThatDay_ThenNoneIsDueUntilTheNextDay()
    {
        var sweeps = new RetentionSweeps();

        sweeps.Swept(s_now);

        Assert.Equal((false, true), (sweeps.Due(s_now.AddHours(23)), sweeps.Due(s_now.AddDays(1))));
    }

    [UnitFact]
    public void GivenASweepLateInATimeZoneBehindUtc_WhenAskedAfterUtcMidnight_ThenTheUtcDayDecides()
    {
        var sweeps = new RetentionSweeps();

        // 31 December at 22:00 in Brasília is 1 January at 01:00 UTC.
        sweeps.Swept(new DateTimeOffset(2026, 12, 31, 22, 0, 0, TimeSpan.FromHours(-3)));

        Assert.False(sweeps.Due(new DateTimeOffset(2027, 1, 1, 2, 0, 0, TimeSpan.Zero)));
    }
}
