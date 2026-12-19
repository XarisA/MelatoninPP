namespace MelatoninPP.Core.Gamma;

using MelatoninPP.Core.Color;

/// <summary>
/// Abstraction over the gamma hardware controller, so higher-level components
/// (transition engine, scheduler, tray) can be tested against a fake.
/// </summary>
public interface IGammaController : IDisposable
{
    IReadOnlyList<DisplayInfo> Displays { get; }

    /// <summary>Applies a color adjustment instantly (and persists state).</summary>
    void Apply(ColorAdjustment adjustment, IntPtr? monitor = null);

    /// <summary>
    /// Applies a raw ramp without persisting state — used by the transition
    /// engine during animation ticks. Still captures the baseline on first use.
    /// </summary>
    void ApplyRamp(GammaRamp ramp, IntPtr? monitor = null);

    /// <summary>The ramp currently set on a display, as far as we can observe it.</summary>
    GammaRamp? GetCurrentRamp(DisplayInfo display);

    /// <summary>Persists baselines to the state file (call after a finished sequence).</summary>
    void PersistState();

    /// <summary>Restores baselines on the specified monitor (or all).</summary>
    void Reset(IntPtr? monitor = null);

    /// <summary>Re-enumerates monitors (call on display-topology changes).</summary>
    void RefreshDisplays();
}
