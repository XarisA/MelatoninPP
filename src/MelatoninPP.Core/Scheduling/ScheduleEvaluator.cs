namespace MelatoninPP.Core.Scheduling;

using MelatoninPP.Core.Config;

public enum SchedulePhase
{
    Day,
    Transition,
    Night,
}

/// <summary>Result of evaluating the schedule at one instant.</summary>
public sealed record ScheduleEvaluation(
    double Temperature,
    SchedulePhase Phase,
    double? ElevationDegrees);

/// <summary>
/// Turns config + time into a target color temperature.
///
/// Solar mode uses the classic redshift elevation bands:
///   elevation >= +5 deg  => full day temperature
///   elevation <= -5 deg  => full night temperature
///   in between           => linear blend
/// Fixed mode uses dayStart/nightStart local times (no gradient).
/// </summary>
public static class ScheduleEvaluator
{
    public const double DayThreshold = 5.0;
    public const double NightThreshold = -5.0;

    public static ScheduleEvaluation Evaluate(AppConfig config, DateTimeOffset when)
    {
        bool solarReady = config.ScheduleMode == ScheduleMode.Solar
                          && config.Latitude is not null
                          && config.Longitude is not null;

        if (solarReady)
        {
            double elevation = SolarPosition.GetElevationDegrees(
                when.ToUniversalTime(), config.Latitude!.Value, config.Longitude!.Value);

            if (elevation >= DayThreshold)
            {
                return new ScheduleEvaluation(config.DayTemperature, SchedulePhase.Day, elevation);
            }

            if (elevation <= NightThreshold)
            {
                return new ScheduleEvaluation(config.NightTemperature, SchedulePhase.Night, elevation);
            }

            // Linear blend night -> day across the two thresholds.
            double t = (elevation - NightThreshold) / (DayThreshold - NightThreshold);
            double temp = config.NightTemperature + (config.DayTemperature - config.NightTemperature) * t;
            return new ScheduleEvaluation(temp, SchedulePhase.Transition, elevation);
        }

        // Fixed schedule fallback (also the fallback when solar coords are unset).
        var local = when.ToLocalTime().TimeOfDay;
        var dayStart = ParseTime(config.DayStart, new TimeSpan(7, 30, 0));
        var nightStart = ParseTime(config.NightStart, new TimeSpan(21, 0, 0));

        bool isDay = IsDayAt(local, dayStart, nightStart);
        return new ScheduleEvaluation(
            isDay ? config.DayTemperature : config.NightTemperature,
            isDay ? SchedulePhase.Day : SchedulePhase.Night,
            ElevationDegrees: null);
    }

    /// <summary>True when the local time-of-day is between dayStart and nightStart.
    /// Handles the normal case (dayStart < nightStart) and the inverted one for night-shift users).</summary>
    public static bool IsDayAt(TimeSpan localTime, TimeSpan dayStart, TimeSpan nightStart)
    {
        if (dayStart <= nightStart)
        {
            return localTime >= dayStart && localTime < nightStart;
        }

        // Inverted range wraps midnight: day is outside the (nightStart..dayStart) gap.
        return localTime >= dayStart || localTime < nightStart;
    }

    private static TimeSpan ParseTime(string value, TimeSpan fallback) =>
        TimeOnly.TryParseExact(value, "HH:mm", out var time) ? time.ToTimeSpan() : fallback;
}
