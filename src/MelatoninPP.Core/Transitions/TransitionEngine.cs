namespace MelatoninPP.Core.Transitions;

using System.Diagnostics;
using MelatoninPP.Core.Color;
using MelatoninPP.Core.Gamma;

/// <summary>
/// Animates gamma ramps from the current display state toward a target
/// color adjustment over a duration, ticking at a fixed frame interval.
///
/// Design notes:
/// - Starts from the ramps actually on screen (via GetCurrentRamp), so a new
///   transition begun mid-way supersedes smoothly instead of jumping.
/// - Superseding a running transition cancels it before starting; only one
///   animation runs at a time (thread-safe).
/// - Zero duration => instant apply.
/// </summary>
public sealed class TransitionEngine : IDisposable
{
    /// <summary>Frame interval for ramp updates. Gamma sets are cheap on
    /// modern GPUs; 40ms (25 fps) is smooth without hammering the driver.</summary>
    public static readonly TimeSpan DefaultFrameInterval = TimeSpan.FromMilliseconds(40);

    private readonly IGammaController _controller;
    private readonly TimeSpan _frameInterval;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private CancellationTokenSource? _cts;
    private Task? _runner;
    private bool _disposed;

    public event Action<double>? Progress; // 0..1, raised per frame (optional UI hook)

    public TransitionEngine(IGammaController controller, TimeSpan? frameInterval = null)
    {
        _controller = controller ?? throw new ArgumentNullException(nameof(controller));
        _frameInterval = frameInterval ?? DefaultFrameInterval;
    }

    /// <summary>
    /// Transitions all displays (or a specific one) to the target adjustment.
    /// Non-blocking: returns a task that completes when the animation (or
    /// instant apply) finishes. Calling again while running supersedes.
    /// </summary>
    public async Task TransitionAsync(
        ColorAdjustment target,
        TimeSpan duration,
        IntPtr? monitor = null,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        CancellationToken token;
        Task runner;
        CancellationTokenSource? linked = null;

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            CancelRunningUnsafe();

            var ramp = GammaRamp.FromAdjustment(target);

            if (duration <= TimeSpan.Zero)
            {
                _controller.Apply(target, monitor);
                _controller.PersistState();
                return;
            }

            var cts = new CancellationTokenSource();
            linked = CancellationTokenSource.CreateLinkedTokenSource(
                cts.Token, cancellationToken);
            _cts = cts;
            token = linked.Token;

            runner = RunAsync(ramp, duration, monitor, token);
            _runner = runner;
        }
        finally
        {
            _gate.Release();
        }

        try
        {
            await runner.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Superseded or cancelled — leave the display wherever the
            // animation stopped; the superseding transition takes over.
        }
        finally
        {
            linked?.Dispose();
        }
    }

    private async Task RunAsync(
        GammaRamp targetRamp,
        TimeSpan duration,
        IntPtr? monitor,
        CancellationToken ct)
    {
        // Snapshot the starting ramps per display from observed state.
        var starts = new Dictionary<DisplayInfo, GammaRamp>();
        foreach (var display in _controller.Displays)
        {
            if (monitor is not null && display.MonitorHandle != monitor.Value) continue;
            starts[display] = _controller.GetCurrentRamp(display) ?? GammaRamp.Linear();
        }

        if (starts.Count == 0)
        {
            _controller.ApplyRamp(targetRamp, monitor);
            return;
        }

        var sw = Stopwatch.StartNew();
        bool finalApplied = false;

        while (!ct.IsCancellationRequested)
        {
            double t = sw.Elapsed.TotalMilliseconds / duration.TotalMilliseconds;
            if (t >= 1.0)
            {
                ApplyFrame(starts, targetRamp, 1.0, monitor);
                finalApplied = true;
                break;
            }

            ApplyFrame(starts, targetRamp, EaseInOut(t), monitor);
            Progress?.Invoke(t);

            var remaining = duration - sw.Elapsed;
            if (remaining > _frameInterval)
            {
                await Task.Delay(_frameInterval, ct).ConfigureAwait(false);
            }
            else
            {
                await Task.Delay(TimeSpan.FromMilliseconds(
                    Math.Max(1.0, remaining.TotalMilliseconds)), ct).ConfigureAwait(false);
            }
        }

        if (finalApplied)
        {
            Progress?.Invoke(1.0);
            _controller.PersistState();
        }
    }

    private void ApplyFrame(
        Dictionary<DisplayInfo, GammaRamp> starts,
        GammaRamp target,
        double amount,
        IntPtr? monitor)
    {
        foreach (var (display, start) in starts)
        {
            var frame = GammaRamp.Lerp(start, target, amount);
            _controller.ApplyRamp(frame, display.MonitorHandle);
        }
    }

    /// <summary>Smoothstep-style easing: gentle start, gentle stop.</summary>
    private static double EaseInOut(double t) => t * t * (3.0 - 2.0 * t);

    /// <summary>Cancels any running transition, leaving ramps where they are.</summary>
    public void Cancel()
    {
        _gate.Wait();
        try
        {
            CancelRunningUnsafe();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void CancelRunningUnsafe()
    {
        try
        {
            _cts?.Cancel();
        }
        catch { /* already disposed */ }
        _cts?.Dispose();
        _cts = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        Cancel();
        _gate.Dispose();
        _disposed = true;
    }
}
