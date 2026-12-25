namespace MelatoninPP.Core.Gamma;

using System.Text.Json;
using MelatoninPP.Core.Color;
using MelatoninPP.Core.Gamma.Interop;

/// <summary>One physical monitor, as we see it.</summary>
public sealed record DisplayInfo(
    string Name,
    IntPtr MonitorHandle,
    bool IsPrimary);

/// <summary>
/// Gamma controller for all attached monitors: applies adjustments, grabs the
/// factory baseline, keeps a little state file so a crash can still be undone, and resets.
///
/// The safety model, in short: the first Apply on a display snapshots its ramp (in memory + on disk).
/// Reset uses that snapshot, falls back to the file and if all else fails goes back to a plain linear ramp.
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
        // Default state file: %LOCALAPPDATA%\melatoninpp\gamma-state.json
        _stateFilePath = stateFilePath
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "melatoninpp", "gamma-state.json");
        RefreshDisplays();
    }

    // Snapshot, so callers can't poke at our list.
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
            // GetMonitorInfoW gives us the GDI device name and the primary flag.
            // CreateDCW("\\.\DISPLAYn") then opens a per-monitor DC for gamma calls.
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

    /// <summary>Applies an adjustment and writes the state file. Captures the baseline on first use.</summary>
    public void Apply(ColorAdjustment adjustment, IntPtr? monitor = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        foreach (var d in Target(monitor))
        {
            ApplyRampInternal(d, GammaRamp.FromAdjustment(adjustment), captureBaseline: true);
        }

        SaveState();
    }

    /// <summary>Same as Apply, but for a raw ramp and with no disk write.
    /// The transition engine calls this on every animation tick. Still captures the baseline on first use.</summary>
    public void ApplyRamp(GammaRamp ramp, IntPtr? monitor = null)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        foreach (var d in Target(monitor))
        {
            ApplyRampInternal(d, ramp, captureBaseline: true);
        }
    }

    /// <summary>Flush baselines to disk. The engine calls this once a transition
    /// lands (or gets superseded), instead of on every frame.</summary>
    public void PersistState() => SaveState();

    /// <summary>What we last set on this display. If we never touched it, ask the hardware instead.</summary>
    public GammaRamp? GetCurrentRamp(DisplayInfo display)
    {
        var d = _displays.FirstOrDefault(x => x.Info == display);
        if (d is null || d.Hdc == IntPtr.Zero) return null;
        if (d.Applied is not null) return d.Applied;
        return NativeMethods.TryGetGamma(d.Hdc);
    }

    /// <summary>Forgets what we last applied so the next transition starts from the
    /// ramp actually on the display (via GetCurrentRamp -> TryGetGamma) instead of a
    /// cached stale value. Call after the hardware may have been reset out from under
    /// us: system resume, display topology change, a driver resetting the LUT.</summary>
    public void InvalidateApplied()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        foreach (var d in _displays)
        {
            d.Applied = null;
        }
    }

    /// <summary>Puts the original ramps back. Tries our snapshot first, then the state file, then a plain linear ramp.
    /// Safe to call twice, and safe to call even if we never applied anything this session.</summary>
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

        // Everything is back to baseline, so the state file has done its job.
        TryDeleteStateFile();
    }

    // The only place that actually talks to SetDeviceGammaRamp.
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

    // Only capture once, the first time we touch a display.
    private void CaptureBaseline(DisplayState d)
    {
        if (d.Baseline is not null) return;

        var current = NativeMethods.TryGetGamma(d.Hdc);
        d.Baseline = current is not null && !current.IsLinear
            ? current
            : GammaRamp.Linear();
    }

    // null => all displays, otherwise just the one with that monitor handle.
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
            // Persistence is best-effort.. the in-memory baseline is still valid.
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
            // Missing or corrupt state file just means no fallback.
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
        // Just close the DCs we're holding.
        // The ramps stay to be handled by Reset.
        foreach (var d in _displays.Where(d => d.Hdc != IntPtr.Zero))
            NativeMethods.CloseDc(d.Hdc);
        _displays.Clear();
        _disposed = true;
    }
}

/// <summary>Raised when the display driver refuses a gamma ramp.</summary>
public sealed class GammaOperationException(string message) : Exception(message);
