namespace MelatoninPP.Core.Config;

using System.Text.Json;
using System.Text.Json.Serialization;
using MelatoninPP.Core.Color;

public enum ScheduleMode
{
    Solar,
    Fixed,
}

/// <summary>
/// User configuration. Serialized as JSON (unknown fields are dropped).
/// </summary>
public sealed class AppConfig
{
    public int DayTemperature { get; set; } = 6500;
    public int NightTemperature { get; set; } = 3500;

    /// <summary>The neutral temperature.</summary>
    public int ReferenceTemperature { get; set; } = 6500;

    /// <summary>Duration of the day-night fade, in minutes (0 = instant, one frame apply).</summary>
    public int TransitionMinutes { get; set; } = 20;

    [JsonConverter(typeof(JsonStringEnumConverter<ScheduleMode>))]
    public ScheduleMode ScheduleMode { get; set; } = ScheduleMode.Solar;

    /// <summary>Coordinates are required for solar mode. Null until the user sets them.</summary>
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    // <summary>Local time is used only in Fixed mode.</summary>
    public string DayStart { get; set; } = "07:30";
    public string NightStart { get; set; } = "21:00";

    /// <summary>Used by the CLI to give immediate feedback.</summary>
    [JsonIgnore]
    public List<string> ValidationWarnings { get; } = [];

    public static AppConfig Default() => new();

    /// <summary>
    /// Normalize some values..fix some out of range values and do some repairs if possible
    /// The config file never bricks the app.
    /// </summary>
    public void Normalize()
    {
        if (DayTemperature is < ColorTemperature.MinKelvin or > ColorTemperature.MaxKelvin)
        {
            ValidationWarnings.Add($"dayTemperature clamped (was {DayTemperature}).");
            DayTemperature = Math.Clamp(DayTemperature, ColorTemperature.MinKelvin, ColorTemperature.MaxKelvin);
        }

        if (NightTemperature is < ColorTemperature.MinKelvin or > ColorTemperature.MaxKelvin)
        {
            ValidationWarnings.Add($"nightTemperature clamped (was {NightTemperature}).");
            NightTemperature = Math.Clamp(NightTemperature, ColorTemperature.MinKelvin, ColorTemperature.MaxKelvin);
        }

        if (ReferenceTemperature is < ColorTemperature.MinKelvin or > ColorTemperature.MaxKelvin)
        {
            ValidationWarnings.Add($"referenceTemperature clamped (was {ReferenceTemperature}).");
            ReferenceTemperature = Math.Clamp(ReferenceTemperature, ColorTemperature.MinKelvin, ColorTemperature.MaxKelvin);
        }

        if (NightTemperature > DayTemperature)
        {
            ValidationWarnings.Add("nightTemperature is warmer than dayTemperature => unusual, but ok.");
        }

        if (TransitionMinutes is < 0 or > 240)
        {
            ValidationWarnings.Add($"transitionMinutes clamped (was {TransitionMinutes}).");
            TransitionMinutes = Math.Clamp(TransitionMinutes, 0, 240);
        }

        if (Latitude is < -90.0 or > 90.0)
        {
            ValidationWarnings.Add($"latitude clamped (was {Latitude}).");
            Latitude = Math.Clamp(Latitude.Value, -90.0, 90.0);
        }

        if (Longitude is < -180.0 or > 180.0)
        {
            ValidationWarnings.Add($"longitude clamped (was {Longitude}).");
            Longitude = Math.Clamp(Longitude.Value, -180.0, 180.0);
        }

        if (!TimeOnly.TryParseExact(DayStart, "HH:mm", out _))
        {
            ValidationWarnings.Add($"dayStart '{DayStart}' is not HH:mm; reset to default.");
            DayStart = "07:30";
        }

        if (!TimeOnly.TryParseExact(NightStart, "HH:mm", out _))
        {
            ValidationWarnings.Add($"nightStart '{NightStart}' is not HH:mm; reset to default.");
            NightStart = "21:00";
        }

        if (ScheduleMode == ScheduleMode.Solar && (Latitude is null || Longitude is null))
        {
            ValidationWarnings.Add(
                "scheduleMode is 'solar' but latitude/longitude are unset.. " +
                "fixed schedule applies until coordinates are provided.");
        }
    }
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNameCaseInsensitive = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AppConfig))]
public sealed partial class AppConfigJsonContext : JsonSerializerContext;
