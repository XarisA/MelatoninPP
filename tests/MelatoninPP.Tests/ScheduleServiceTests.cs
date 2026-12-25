namespace MelatoninPP.Tests;

using MelatoninPP.Core.Config;
using MelatoninPP.Core.Scheduling;
using Xunit;

public class ScheduleServiceTests : IDisposable
{
    private readonly string _dir;

    public ScheduleServiceTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "melatoninpp-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    private string ConfigPath => Path.Combine(_dir, "config.json");

    private ConfigManager Config()
    {
        // Fixed schedule with an always-day range so the target is deterministic.
        File.WriteAllText(ConfigPath, """
            {
              "dayTemperature": 6500,
              "nightTemperature": 3500,
              "transitionMinutes": 0,
              "scheduleMode": "Fixed",
              "dayStart": "00:00",
              "nightStart": "23:59"
            }
            """);
        return new ConfigManager(ConfigPath);
    }

    [Fact]
    public async Task Pause_ResetsRamps_AndResume_Reapplies()
    {
        using var config = Config();
        var fake = new FakeGammaController();
        using var service = new ScheduleService(config, fake, TimeSpan.FromMilliseconds(20));

        service.Start();
        await Task.Delay(200);

        // Day temp is 6500 K => relative adjustment is neutral.
        Assert.False(service.IsPaused);
        Assert.True(fake.DisplaysImpl[0].RampSetCount >= 1);

        service.Pause();
        Assert.True(service.IsPaused);
        Assert.True(fake.ResetWasCalled);

        var countWhilePaused = fake.DisplaysImpl[0].RampSetCount;
        await Task.Delay(120);
        Assert.Equal(countWhilePaused, fake.DisplaysImpl[0].RampSetCount); // no ticks applied

        service.Resume();
        Assert.False(service.IsPaused);
        await Task.Delay(200);
        Assert.True(fake.DisplaysImpl[0].RampSetCount > countWhilePaused);
    }

    [Fact]
    public async Task SuspendFor_SetsResumeAt_AndAutoResumes()
    {
        using var config = Config();
        var fake = new FakeGammaController();
        using var service = new ScheduleService(config, fake, TimeSpan.FromMilliseconds(20));

        service.Start();
        service.SuspendFor(TimeSpan.FromMilliseconds(300));

        Assert.True(service.IsPaused);
        Assert.NotNull(service.ResumeAt);

        await Task.Delay(700);
        Assert.False(service.IsPaused);
        Assert.Null(service.ResumeAt);
    }

    [Fact]
    public async Task Refresh_InvalidatesCachedRamps_AndReappliesCurrentTarget()
    {
        using var config = Config();
        var fake = new FakeGammaController();
        using var service = new ScheduleService(config, fake, TimeSpan.FromHours(1));

        service.Start();
        await Task.Delay(200);

        var setsBefore = fake.DisplaysImpl[0].RampSetCount;
        Assert.True(setsBefore >= 1);

        // Simulate the display coming back from sleep: the OS has reset the LUT
        // behind our back. Refresh must drop the cached ramp and re-apply.
        service.Refresh();
        await Task.Delay(200);

        Assert.Equal(1, fake.InvalidateAppliedCount);
        Assert.True(fake.DisplaysImpl[0].RampSetCount > setsBefore,
            "Refresh should re-apply the target even though it did not change");
    }

    [Fact]
    public async Task Refresh_WhilePaused_DoesNothing()
    {
        using var config = Config();
        var fake = new FakeGammaController();
        using var service = new ScheduleService(config, fake, TimeSpan.FromMilliseconds(20));

        service.Start();
        await Task.Delay(150);
        service.Pause();
        Assert.True(service.IsPaused);

        service.Refresh();
        await Task.Delay(100);

        Assert.Equal(0, fake.InvalidateAppliedCount);
        Assert.True(service.IsPaused);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }
}
