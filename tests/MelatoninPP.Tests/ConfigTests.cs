namespace MelatoninPP.Tests;

using MelatoninPP.Core.Config;
using Xunit;

public class ConfigTests : IDisposable
{
    private readonly string _dir;

    public ConfigTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "melatoninpp-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    private string ConfigPath => Path.Combine(_dir, "config.json");

    [Fact]
    public void DefaultPath_IsNextToExe()
    {
        using var manager = new ConfigManager();

        Assert.Equal(
            Path.Combine(AppContext.BaseDirectory, "config.json"),
            manager.ConfigPath);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults_NoWrite()
    {
        using var manager = new ConfigManager(ConfigPath);

        Assert.Equal(6500, manager.Current.DayTemperature);
        Assert.Equal(3500, manager.Current.NightTemperature);
        Assert.False(File.Exists(ConfigPath));
    }

    [Fact]
    public void Load_ValidFile_RoundTripsValues()
    {
        File.WriteAllText(ConfigPath, """
            {
              "dayTemperature": 6000,
              "nightTemperature": 3200,
              "transitionMinutes": 45,
              "scheduleMode": "Fixed",
              "dayStart": "06:45",
              "nightStart": "20:15",
              "latitude": 37.98,
              "longitude": 23.73
            }
            """);

        using var manager = new ConfigManager(ConfigPath);
        var c = manager.Current;

        Assert.Equal(6000, c.DayTemperature);
        Assert.Equal(3200, c.NightTemperature);
        Assert.Equal(45, c.TransitionMinutes);
        Assert.Equal(ScheduleMode.Fixed, c.ScheduleMode);
        Assert.Equal("06:45", c.DayStart);
        Assert.Equal(37.98, c.Latitude);
    }

    [Fact]
    public void Load_MalformedFile_FallsBackToDefaults_AndDoesNotThrow()
    {
        File.WriteAllText(ConfigPath, "{ this is not json");

        using var manager = new ConfigManager(ConfigPath);

        Assert.Equal(6500, manager.Current.DayTemperature);
    }

    [Fact]
    public void Load_OutOfRangeValues_AreClampedWithWarnings()
    {
        File.WriteAllText(ConfigPath, """
            {
              "dayTemperature": 99999,
              "nightTemperature": 100,
              "transitionMinutes": -5,
              "latitude": 500,
              "longitude": -900,
              "dayStart": "bananas"
            }
            """);

        using var manager = new ConfigManager(ConfigPath);
        var c = manager.Current;

        Assert.Equal(40000, c.DayTemperature);
        Assert.Equal(1000, c.NightTemperature);
        Assert.Equal(0, c.TransitionMinutes);
        Assert.Equal(90, c.Latitude);
        Assert.Equal(-180, c.Longitude);
        Assert.Equal("07:30", c.DayStart);
        Assert.NotEmpty(c.ValidationWarnings);
    }

    [Fact]
    public void SolarMode_WithoutCoordinates_Warns()
    {
        File.WriteAllText(ConfigPath, """{ "scheduleMode": "Solar" }""");

        using var manager = new ConfigManager(ConfigPath);

        Assert.Contains(manager.Current.ValidationWarnings,
            w => w.Contains("latitude", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Save_WritesAtomically_AndRoundTrips()
    {
        using var manager = new ConfigManager(ConfigPath);
        var c = AppConfig.Default();
        c.NightTemperature = 3800;
        c.Latitude = 37.98;
        c.Longitude = 23.73;

        manager.Save(c);

        Assert.True(File.Exists(ConfigPath));
        Assert.DoesNotContain("tmp", Path.GetFileName(ConfigPath));

        // Reload via a fresh manager to prove persistence.
        using var reloaded = new ConfigManager(ConfigPath);
        Assert.Equal(3800, reloaded.Current.NightTemperature);
        Assert.Equal(37.98, reloaded.Current.Latitude);
    }

    [Fact]
    public async Task HotReload_DetectsExternalEdit()
    {
        File.WriteAllText(ConfigPath, """{ "nightTemperature": 3000 }""");
        using var manager = new ConfigManager(ConfigPath);

        var tcs = new TaskCompletionSource<AppConfig>(TaskCreationOptions.RunContinuationsAsynchronously);
        manager.Changed += (c, _) => tcs.TrySetResult(c);

        // External edit (as if the user saved from an editor).
        await Task.Delay(150);
        File.WriteAllText(ConfigPath, """{ "nightTemperature": 2900 }""");

        var reloaded = await tcs.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(2900, reloaded.NightTemperature);
        Assert.Equal(2900, manager.Current.NightTemperature);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort */ }
    }
}
