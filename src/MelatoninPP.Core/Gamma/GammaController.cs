namespace MelatoninPP.Core.Gamma;

using System.Text.Json;
using MelatoninPP.Core.Color;
using MelatoninPP.Core.Gamma.Interop;

/// <summary>Information about one attached physical display.</summary>
public sealed record DisplayInfo(
    string Name,
    IntPtr MonitorHandle,
    bool IsPrimary);

/// <summary>
/// High-level gamma controller over all attached monitors: applies
/// adjustments, captures baselines, persists restore state, and can reset.
///
/// Safety model: the first <see cref="Apply"/> on a given display captures
/// the factory ramp (memory + state file). Reset uses the in-memory
/// baseline, falling back to the stored file (crash recovery), and finally
/// to a synthetic linear ramp.
/// </summary>
public sealed class GammaController : IGammaController
{
    private readonly string _stateFilePath;
    private readonly List<DisplayState> _displays = [];
    private bool _disposed;

    private sealed class DisplayState
    {
        public required DisplayInfo Info;
        public IntPtr Hdc;
        public GammaRamp? Baseline;
        public GammaRamp? Applied;
    }

    public GammaController(string? stateFilePath = null)
    {
        _stateFilePath = stateFilePath
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "melatoninpp", "gamma-state.json");
        RefreshDisplays();
    }

    public IReadOnlyList<DisplayInfo> Displays => _displays.Select(d => d.Info).ToList();

    /// <summary>Re-enumerates monitors. Call on display topology changes
    /// (WM_DISPLAYCHANGE; re-wiring for phase 4+).</summary>
    public void RefreshDisplays()
    {
        foreach (var d in _displays.Where(d => d.Hdc != IntPtr.Zero))
        {
            NativeMethods.CloseDc(d.Hdc);
        }
        _displays.Clear();

        var collected = new List<DisplayState>();
        int current = 0;
        NativeMethods.EnumMonitors(monitor =>
        {
            // GetMonitorInfoW gives the GDI device name and primary flag;
            // CreateDCW("\\.\DISPLAYn") opens a per-monitor DC for gamma.
            var (deviceName, isPrimary) = NativeMethods.GetMonitorName(monitor);
            if (string.IsNullOrEmpty(deviceName))
            {
                deviceName = $"Display {current + 1}";
            }
            string devicePath = string.IsNullOrEmpty(deviceName)
                ? "\\\\.\\DISPLAY" + (current + 1)
                : deviceName;

            var info = new DisplayInfo(deviceName, monitor, isPrimary);
            var dc = NativeMethods.OpenMonitorDc(devicePath);

            collected.Add(new DisplayState { Info = info, Hdc = dc });
            current++;
            return true;
        });

        _displays.AddRange(collected);
    }

    /// <summary>
    /// Applies a color adjustment instantly (and persists state).
    /// Captures the baseline first if not done yet.
    /// </summary>
    public void Apply(ColorAdjustment adjustment, IntPtr? monitor = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        foreach (var d in Target(monitor))
        {
            ApplyRampInternal(d, GammaRamp.FromAdjustment(adjustment), captureBaseline: true);
        }

        SaveState();
    }

    /// <summary>
    /// Applies a raw ramp without persisting state — used by the transition
    /// engine during animation ticks. Still captures the baseline on first use.
    /// </summary>
    public void ApplyRamp(GammaRamp ramp, IntPtr? monitor = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        foreach (var d in Target(monitor))
        {
            ApplyRampInternal(d, ramp, captureBaseline: true);
        }
    }

    /// <summary>Explicitly persists baselines to the state file; called by the
    /// transition engine after a completed (or superseded) transition.</summary>
    public void PersistState() => SaveState();

    /// <summary>The ramp currently set on a display, from our tracked state.
    /// Falls back to reading the hardware when untracked.</summary>
    public GammaRamp? GetCurrentRamp(DisplayInfo display)
    {
        var d = _displays.FirstOrDefault(x => x.Info == display);
        if (d is null || d.Hdc == IntPtr.Zero) return null;
        if (d.Applied is not null) return d.Applied;
        return NativeMethods.TryGetGamma(d.Hdc);
    }

    /// <summary>
    /// Restores the captured baseline (or stored/file/linear fallback).
    /// Safe to call repeatedly, including after crashes in later sessions.
    /// </summary>
    public void Reset(IntPtr? monitor = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        foreach (var d in Target(monitor))
        {
            if (d.Hdc == IntPtr.Zero) continue;

            GammaRamp ramp =
                d.Baseline
                ?? TryLoadStoredBaseline(d.Info)
                ?? GammaRamp.Linear();

            NativeMethods.SetDeviceGammaRampManaged(d.Hdc, ramp.Data);
            d.Applied = null;
        }

        // Baselines restored; stored state no longer needed.
        TryDeleteStateFile();
    }

    private void ApplyRampInternal(DisplayState d, GammaRamp ramp, bool captureBaseline)
    {
        if (d.Hdc == IntPtr.Zero) return;

        if (captureBaseline)
        {
            CaptureBaseline(d);
        }

        if (NativeMethods.SetDeviceGammaRampManaged(d.Hdc, ramp.Data))
        {
            d.Applied = ramp;
        }
        else
        {
            throw new GammaOperationException(
                $"SetDeviceGammaRamp failed for '{d.Info.Name}'. " +
                "The driver may reject ramps while HDR is enabled.");
        }
    }

    private void CaptureBaseline(DisplayState d)
    {
        if (d.Baseline is not null) return;

        // Heuristic: read the current ramp; if it looks untouched (linear),
        // use a synthetic linear ramp as the baseline to avoid persisting
        // whatever another tool might have left behind.
        var current = NativeMethods.TryGetGamma(d.Hdc);
        d.Baseline = current is not null && !current.IsLinear
            ? current
            : GammaRamp.Linear();
    }

    private IEnumerable<DisplayState> Target(IntPtr? monitor) =>
        monitor is null ? _displays : _displays.Where(d => d.Info.MonitorHandle == monitor.Value);

    // ---- state persistence -------------------------------------------------

    private sealed record StoredState(DateTimeOffset SavedUtc, List<StoredDisplay> Displays);
    private sealed record StoredDisplay(string Name, ushort[] Ramp);

    private void SaveState()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_stateFilePath)!);
            var stored = new StoredState(
                DateTimeOffset.UtcNow,
                _displays
                    .Where(d => d.Baseline is not null)
                    .Select(d => new StoredDisplay(d.Info.Name, d.Baseline!.Data))
                    .ToList());
            File.WriteAllText(_stateFilePath, JsonSerializer.Serialize(stored));
        }
        catch
        {
            // Persistence is best-effort; in-memory baseline still valid.
        }
    }

    private GammaRamp? TryLoadStoredBaseline(DisplayInfo info)
    {
        try
        {
            if (!File.Exists(_stateFilePath)) return null;

            var stored = JsonSerializer.Deserialize<StoredState>(File.ReadAllText(_stateFilePath));
            var match = stored?.Displays.FirstOrDefault(x => x.Name == info.Name);
            return match is not null ? new GammaRamp(match.Ramp) : null;
        }
        catch
        {
            return null;
        }
    }

    private void TryDeleteStateFile()
    {
        try
        {
            if (File.Exists(_stateFilePath)) File.Delete(_stateFilePath);
        }
        catch { /* best-effort */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        foreach (var d in _displays.Where(d => d.Hdc != IntPtr.Zero))
        foreach (var d in _displays.Where(d => d.Hdc != IntPtr.Zero))
            NativeMethods.CloseDc(d.Hdc);
        _displays.Clear();
        _disposed = true;
    }
}

/// <summary>Raised when the display driver refuses a gamma ramp.</summary>
public sealed class GammaOperationException(string message) : Exception(message);
