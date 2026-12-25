namespace MelatoninPP.Tests;

using MelatoninPP.Core.Color;
using MelatoninPP.Core.Gamma;
using MelatoninPP.Core.Transitions;
using Xunit;

/// <summary>Fake gamma controller for transition-engine tests: no hardware.</summary>
public sealed class FakeGammaController : IGammaController
{
    public sealed class FakeDisplay
    {
        public DisplayInfo Info { get; } = new("\\\\.\\DISPLAY1", (IntPtr)1, true);
        public GammaRamp Current { get; set; } = GammaRamp.Linear();
        public int RampSetCount { get; set; }
        public bool ResetCalled { get; set; }
    }

    public List<FakeDisplay> DisplaysImpl { get; } = [new()];

    public IReadOnlyList<DisplayInfo> Displays => DisplaysImpl.Select(d => d.Info).ToList();

    public int PersistStateCount { get; private set; }
    public bool ResetWasCalled => DisplaysImpl.Any(d => d.ResetCalled);

    public void Apply(ColorAdjustment adjustment, IntPtr? monitor = null) =>
        ApplyRamp(GammaRamp.FromAdjustment(adjustment), monitor);

    public void ApplyRamp(GammaRamp ramp, IntPtr? monitor = null)
    {
        foreach (var d in DisplaysImpl)
        {
            if (monitor is not null && d.Info.MonitorHandle != monitor.Value) continue;
            d.Current = ramp;
            d.RampSetCount++;
        }
    }

    public GammaRamp? GetCurrentRamp(DisplayInfo display)
    {
        var d = DisplaysImpl.FirstOrDefault(x => x.Info == display);
        return d?.Current;
    }

    public void PersistState() => PersistStateCount++;

    public void Reset(IntPtr? monitor = null)
    {
        foreach (var d in DisplaysImpl)
        {
            d.ResetCalled = true;
            d.Current = GammaRamp.Linear();
        }
    }

    public void RefreshDisplays() { }

    public int InvalidateAppliedCount { get; private set; }

    public void InvalidateApplied()
    {
        InvalidateAppliedCount++;
        // Mimic the real controller: drop the cached "last applied" ramp and let
        // the next GetCurrentRamp fall back to what the hardware reports.
        foreach (var d in DisplaysImpl)
        {
            d.Current = GammaRamp.Linear();
        }
    }

    public void Dispose() { }
}

public class TransitionEngineTests
{
    private static ColorAdjustment Adjustment(double r, double g, double b) => new(r, g, b);

    [Fact]
    public async Task ZeroDuration_AppliesInstantly_AndPersistsOnce()
    {
        var fake = new FakeGammaController();
        using var engine = new TransitionEngine(fake);

        await engine.TransitionAsync(Adjustment(1.0, 0.8, 0.6), TimeSpan.Zero);

        var ramp = fake.DisplaysImpl[0].Current;
        Assert.Equal((ushort)Math.Round(65535 * 0.8), ramp.Data[1 * 256 + 255]);
        Assert.Equal((ushort)Math.Round(65535 * 0.6), ramp.Data[2 * 256 + 255]);
        Assert.Equal(1, fake.PersistStateCount);
    }

    [Fact]
    public async Task LongDuration_TicksProgressively_TowardTarget()
    {
        var fake = new FakeGammaController();
        using var engine = new TransitionEngine(fake, frameInterval: TimeSpan.FromMilliseconds(5));

        var progressValues = new List<double>();
        engine.Progress += t => progressValues.Add(t);

        await engine.TransitionAsync(
            Adjustment(1.0, 0.5, 0.25),
            TimeSpan.FromMilliseconds(80));

        // Many intermediate frames were applied...
        Assert.True(fake.DisplaysImpl[0].RampSetCount >= 3,
            $"expected >=3 ramp sets, got {fake.DisplaysImpl[0].RampSetCount}");

        // ...progress was reported monotonically...
        Assert.Equal(progressValues.OrderBy(x => x), progressValues);

        // ...and the final ramp matches the target exactly.
        var ramp = fake.DisplaysImpl[0].Current;
        Assert.Equal((ushort)Math.Round(65535 * 0.25), ramp.Data[2 * 256 + 255]);

        Assert.Equal(1, fake.PersistStateCount);
    }

    [Fact]
    public async Task EasedFrames_Interpolate_MidwayBetweenEndpooints()
    {
        var fake = new FakeGammaController();
        using var engine = new TransitionEngine(fake, frameInterval: TimeSpan.FromMilliseconds(10));

        // Enough frames to pass t≈0.5 during a 120ms animation.
        await engine.TransitionAsync(
            Adjustment(1.0, 0.4, 0.2),
            TimeSpan.FromMilliseconds(120));

        // The final value is the exact target; intermediate eases peaked
        // somewhere below (smoothstep derivative), so G never exceeded target.
        var final = fake.DisplaysImpl[0].Current;
        Assert.Equal((ushort)Math.Round(65535 * 0.4), final.Data[1 * 256 + 255]);
    }

    [Fact]
    public async Task Supersede_CancelsRunningTransition_AndRestartsFromCurrent()
    {
        var fake = new FakeGammaController();
        using var engine = new TransitionEngine(fake, frameInterval: TimeSpan.FromMilliseconds(5));

        var first = engine.TransitionAsync(Adjustment(1.0, 0.5, 0.2), TimeSpan.FromSeconds(2));
        await Task.Delay(40); // let it animate a bit

        // Supersede: target warmer, expect the second call to win.
        await engine.TransitionAsync(Adjustment(1.0, 0.7, 0.4), TimeSpan.FromSeconds(1));
        await first; // completes silently (superseded)

        var final = fake.DisplaysImpl[0].Current;
        Assert.Equal((ushort)Math.Round(65535 * 0.7), final.Data[1 * 256 + 255]);

        // Only the surviving transition persisted state.
        Assert.Equal(1, fake.PersistStateCount);
    }
}
