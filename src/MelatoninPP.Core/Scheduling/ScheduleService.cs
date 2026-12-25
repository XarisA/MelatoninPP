namespace MelatoninPP.Core.Scheduling;

using MelatoninPP.Core.Config;
using MelatoninPP.Core.Color;
using MelatoninPP.Core.Gamma;
using MelatoninPP.Core.Transitions;

/// <summary>
/// Long-lived scheduling loop: periodically evaluates the schedule and
/// transitions the displays toward the target temperature.
///
/// - Re-evaluates every <see cref="TickInterval"/> (default 30s).
/// - Re-evaluates immediately when the config hot-reloads.
/// - Only starts a transition when the target actually changed.
/// - Can be paused (ramps reset to baseline) or suspended for a duration,
///   after which it resumes automatically.
/// </summary>
public sealed class ScheduleService : IDisposable
{
    public static readonly TimeSpan DefaultTickInterval = TimeSpan.FromSeconds(30);

    private readonly ConfigManager _config;
    private readonly IGammaController _controller;
    private readonly TransitionEngine _engine;
    private readonly TimeSpan _tickInterval;

    private CancellationTokenSource? _cts;
    private Task? _loop;
    private double? _lastApplied;
    private bool _paused;
    private DateTimeOffset? _resumeAt;
    private CancellationTokenSource? _suspendCts;
    private bool _disposed;

    /// <summary>Raised on every evaluation with the current effective state.</summary>
    public event Action<ScheduleEvaluation>? Evaluated;

    /// <summary>Raised after a new target temperature is handed to the engine.</summary>
    public event Action<double>? TemperatureChanged;

    /// <summary>Raised whenever the pause state changes (pause, resume, suspend).</summary>
    public event Action? PauseStateChanged;

    public ScheduleService(ConfigManager config, IGammaController controller, TimeSpan? tickInterval = null)
    {
        _config = config;
        _controller = controller;
        _tickInterval = tickInterval ?? DefaultTickInterval;
        _engine = new TransitionEngine(controller);
        _config.Changed += OnConfigChanged;
    }

    public ScheduleEvaluation? LastEvaluation { get; private set; }

    public bool IsPaused => _paused;

    /// <summary>Has value for a finite duration end and null for an indefinite pause.</summary>
    public DateTimeOffset? ResumeAt => _resumeAt;

    /// <summary>Starts the scheduling loop.</summary>
    public void Start()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_loop is not null) return;

        _cts = new CancellationTokenSource();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    /// <summary>Stops the loop. Does not reset the display.</summary>
    public async Task StopAsync()
    {
        if (_cts is null) return;
        _cts.Cancel();
        try { await (_loop ?? Task.CompletedTask).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
        _cts.Dispose();
        _cts = null;
        _loop = null;
    }

    /// <summary>
    /// Pauses the schedule: cancels any running transition and restores the
    /// displays to their captured baseline. The loop keeps evaluating but stops touching the ramps.
    /// </summary>
    public void Pause()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_paused) return;

        _paused = true;
        _resumeAt = null;
        CancelSuspendTimer();

        _engine.Cancel();
        _controller.Reset();
        _lastApplied = null;
        PauseStateChanged?.Invoke();
    }

    /// <summary>
    /// Suspends the schedule for a fixed duration, then resumes automatically.
    /// </summary>
    public void SuspendFor(TimeSpan duration)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        Pause();
        _resumeAt = DateTimeOffset.Now + duration;

        CancelSuspendTimer();
        var cts = new CancellationTokenSource();
        _suspendCts = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(duration, cts.Token).ConfigureAwait(false);
                if (!cts.IsCancellationRequested) Resume();
            }
            catch (OperationCanceledException) { /* superseded */ }
        });

        PauseStateChanged?.Invoke();
    }

    /// <summary>
    /// Forces an immediate re-evaluation after the display state may have been
    /// reset out from under us (system resume, display topology change).
    /// Discards the cached per-display ramp so the next transition starts from
    /// what the hardware actually reports, and clears the target-changed gate
    /// so the target is re-applied even when the schedule has not moved.
    /// </summary>
    public void Refresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_paused) return;

        _controller.InvalidateApplied();
        _lastApplied = null;

        if (_cts is { IsCancellationRequested: false })
        {
            var token = _cts.Token;
            _ = Task.Run(async () =>
            {
                try { await TickAsync(token).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch { /* next tick retries */ }
            });
        }
    }

    /// <summary>Resumes after a pause/suspend; the next tick re-applies the target.</summary>
    public void Resume()
    {
        if (!_paused) return;

        _paused = false;
        _resumeAt = null;
        _lastApplied = null; // force re-apply on the next evaluation
        CancelSuspendTimer();
        PauseStateChanged?.Invoke();

        // Evaluate now rather than waiting for the next tick.
        if (_cts is { IsCancellationRequested: false })
        {
            var token = _cts.Token;
            _ = Task.Run(async () =>
            {
                try { await TickAsync(token).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch { /* next tick retries */ }
            });
        }
    }

    private void CancelSuspendTimer()
    {
        try { _suspendCts?.Cancel(); } catch { }
        _suspendCts?.Dispose();
        _suspendCts = null;
    }

    private async Task LoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await TickAsync(ct).ConfigureAwait(false);
                await Task.Delay(_tickInterval, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception)
            {
                // A failed transition must not kill the loop; retry next tick.
                await Task.Delay(_tickInterval, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task TickAsync(CancellationToken ct)
    {
        var config = _config.Current;
        var evaluation = ScheduleEvaluator.Evaluate(config, DateTimeOffset.Now);
        LastEvaluation = evaluation;
        Evaluated?.Invoke(evaluation);

        if (_paused)
        {
            return; // paused: leave the ramps alone (they were reset on Pause)
        }

        // Apply if this is the first evaluation or the target shifted
        // (0.25 K noise threshold avoids re-triggering on float jitter).
        if (_lastApplied is null || Math.Abs(evaluation.Temperature - _lastApplied.Value) >= 0.25)
        {
            _lastApplied = evaluation.Temperature;
            TemperatureChanged?.Invoke(evaluation.Temperature);

            var adjustment = ColorTemperature.FromKelvinRelative(
                evaluation.Temperature, config.ReferenceTemperature);

            var duration = TimeSpan.FromMinutes(Math.Max(0, config.TransitionMinutes));
            await _engine.TransitionAsync(adjustment, duration, cancellationToken: ct)
                         .ConfigureAwait(false);
        }
    }

    private void OnConfigChanged(AppConfig config, string? error)
    {
        // Config hot reload: evaluate right away instead of waiting for the tick.
        if (_cts is { IsCancellationRequested: false })
        {
            var token = _cts.Token;
            _ = Task.Run(async () =>
            {
                try { await TickAsync(token).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch { /* next tick retries */ }
            });
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _config.Changed -= OnConfigChanged;
        CancelSuspendTimer();
        try { StopAsync().GetAwaiter().GetResult(); } catch { }
        _engine.Dispose();
    }
}
