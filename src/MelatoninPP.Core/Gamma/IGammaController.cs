namespace MelatoninPP.Core.Gamma;

using MelatoninPP.Core.Color;

public interface IGammaController : IDisposable
{
    IReadOnlyList<DisplayInfo> Displays { get; }

    void Apply(ColorAdjustment adjustment, IntPtr? monitor = null);

    void ApplyRamp(GammaRamp ramp, IntPtr? monitor = null);

    GammaRamp? GetCurrentRamp(DisplayInfo display);

    void PersistState();

    void Reset(IntPtr? monitor = null);

    void RefreshDisplays();

    void InvalidateApplied();
}
