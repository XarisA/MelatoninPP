namespace MelatoninPP.Tests;

using MelatoninPP.Core.Config;
using MelatoninPP.Core.Scheduling;
using Xunit;

public class SolarPositionTests
{
    // Athens: 37.98 N, 23.73 E.

    [Fact]
    public void Noon_SummerSolstice_IsHigh()
    {
        // 2026-06-21 ~09:30 UTC => local solar noon-ish in Athens (UTC+3).
        var elevation = SolarPosition.GetElevationDegrees(
            new DateTimeOffset(2026, 6, 21, 9, 30, 0, TimeSpan.Zero), 37.98, 23.73);

        // Max possible elevation at this latitude on the solstice ~75.5 deg.
        Assert.InRange(elevation, 70.0, 77.0);
    }

    [Fact]
    public void Midnight_SummerSolstice_IsBelowHorizon()
    {
        var elevation = SolarPosition.GetElevationDegrees(
            new DateTimeOffset(2026, 6, 21, 21, 30, 0, TimeSpan.Zero), 37.98, 23.73);

        Assert.True(elevation < 0.0, $"expected below horizon, got {elevation}");
        Assert.InRange(elevation, -35.0, -15.0);
    }

    [Fact]
    public void Sunrise_IsNearZero()
    {
        // Around 03:00 UTC (06:00 local) in Athens in late June.
        double before = SolarPosition.GetElevationDegrees(
            new DateTimeOffset(2026, 6, 21, 2, 50, 0, TimeSpan.Zero), 37.98, 23.73);
        double after = SolarPosition.GetElevationDegrees(
            new DateTimeOffset(2026, 6, 21, 3, 10, 0, TimeSpan.Zero), 37.98, 23.73);

        Assert.True(before < after, "elevation must rise through sunrise");
        Assert.True(before < 5.0 && after > -1.0,
            $"expected near-horizon crossing, got {before} -> {after}");
    }

    [Fact]
    public void WinterNoon_IsLowerThanSummerNoon()
    {
        double summer = SolarPosition.GetElevationDegrees(
            new DateTimeOffset(2026, 6, 21, 9, 30, 0, TimeSpan.Zero), 37.98, 23.73);
        double winter = SolarPosition.GetElevationDegrees(
            new DateTimeOffset(2026, 12, 21, 10, 30, 0, TimeSpan.Zero), 37.98, 23.73);

        Assert.True(winter < summer);
        Assert.InRange(winter, 25.0, 33.0); // ~90 - 37.98 - 23.44
    }

    [Fact]
    public void Equator_AtEquinoxNoon_IsNearlyZenith()
    {
        double elevation = SolarPosition.GetElevationDegrees(
            new DateTimeOffset(2026, 3, 20, 12, 0, 0, TimeSpan.Zero), 0.0, 0.0);

        Assert.InRange(elevation, 85.0, 90.0);
    }
}

public class ScheduleEvaluatorTests
{
    private static AppConfig SolarConfig() => new()
    {
        ScheduleMode = ScheduleMode.Solar,
        DayTemperature = 6500,
        NightTemperature = 3500,
        Latitude = 37.98,
        Longitude = 23.73,
    };

    [Fact]
    public void Solar_SummerNoon_IsFullDay()
    {
        var ev = ScheduleEvaluator.Evaluate(
            SolarConfig(), new DateTimeOffset(2026, 6, 21, 9, 30, 0, TimeSpan.Zero));

        Assert.Equal(SchedulePhase.Day, ev.Phase);
        Assert.Equal(6500, ev.Temperature);
    }

    [Fact]
    public void Solar_SummerMidnight_IsFullNight()
    {
        var ev = ScheduleEvaluator.Evaluate(
            SolarConfig(), new DateTimeOffset(2026, 6, 21, 21, 30, 0, TimeSpan.Zero));

        Assert.Equal(SchedulePhase.Night, ev.Phase);
        Assert.Equal(3500, ev.Temperature);
    }

    [Fact]
    public void Solar_BetweenThresholds_BlendsLinearly()
    {
        // Find a time with elevation strictly between -5 and +5 by brute force
        // around dawn in Athens; then assert the blend matches the formula.
        var config = SolarConfig();
        var baseTime = new DateTimeOffset(2026, 6, 21, 2, 30, 0, TimeSpan.Zero);
        ScheduleEvaluation? transition = null;

        for (int i = 0; i < 180; i++)
        {
            var ev = ScheduleEvaluator.Evaluate(config, baseTime.AddMinutes(i));
            if (ev.Phase == SchedulePhase.Transition)
            {
                transition = ev;
                break;
            }
        }

        Assert.NotNull(transition);
        double expected = 3500 + (6500 - 3500) * (transition!.ElevationDegrees!.Value - (-5.0)) / 10.0;
        Assert.Equal(expected, transition.Temperature, 3);
    }

    [Fact]
    public void Fixed_DayAndNight_TimesRespected()
    {
        var config = new AppConfig
        {
            ScheduleMode = ScheduleMode.Fixed,
            DayTemperature = 6500,
            NightTemperature = 3500,
            DayStart = "07:30",
            NightStart = "21:00",
        };

        var local = DateTimeOffset.Now.Date; // local date at midnight
        var noon = new DateTimeOffset(local.AddHours(12), TimeZoneInfo.Local.GetUtcOffset(local));
        var midnight = new DateTimeOffset(local.AddHours(1), TimeZoneInfo.Local.GetUtcOffset(local));

        Assert.Equal(SchedulePhase.Day, ScheduleEvaluator.Evaluate(config, noon).Phase);
        Assert.Equal(SchedulePhase.Night, ScheduleEvaluator.Evaluate(config, midnight).Phase);
    }

    [Fact]
    public void SolarWithoutCoordinates_FallsBackToFixed()
    {
        var config = new AppConfig
        {
            ScheduleMode = ScheduleMode.Solar,
            DayTemperature = 6500,
            NightTemperature = 3500,
            DayStart = "07:30",
            NightStart = "21:00",
        };

        var ev = ScheduleEvaluator.Evaluate(config, DateTimeOffset.Now);

        Assert.Null(ev.ElevationDegrees);
        Assert.True(ev.Phase is SchedulePhase.Day or SchedulePhase.Night);
    }

    [Fact]
    public void IsDayAt_HandlesInvertedRange()
    {
        var day = new TimeSpan(21, 0, 0);
        var night = new TimeSpan(7, 30, 0);

        Assert.True(ScheduleEvaluator.IsDayAt(new TimeSpan(23, 0, 0), day, night));
        Assert.True(ScheduleEvaluator.IsDayAt(new TimeSpan(3, 0, 0), day, night));
        Assert.False(ScheduleEvaluator.IsDayAt(new TimeSpan(10, 0, 0), day, night));
    }
}
