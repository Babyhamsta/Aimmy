using System.Diagnostics;

namespace InputLogic;

internal sealed class TriggerButton(Func<string, (Action down, Action up)> getActions,
    Action<Exception> reportError, Func<long>? timestamp = null,
    Func<int, CancellationToken, Task>? delay = null)
{
    private readonly object _gate = new();
    private readonly Func<long> _now = timestamp ?? Stopwatch.GetTimestamp;
    private readonly Func<int, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private Action? _release;
    private string? _heldBackend;
    private long _generation;
    private bool _pulse;
    private long? _lastClick;
    private long? _sprayMissStart;
    private static readonly TimeSpan SprayMissGrace = TimeSpan.FromMilliseconds(50);

    internal void Release()
    {
        lock (_gate) ReleaseHeld();
    }

    private void ReleaseHeld()
    {
        var up = _release;
        if (up == null) return;
        _release = null;
        _heldBackend = null;
        _sprayMissStart = null;
        _generation++;
        if (_pulse) _lastClick = _now();
        _pulse = false;
        up();
    }

    // Null means there was no new observation. Only an eligible observation can start a press.
    internal void Update(string backend, bool? eligible, bool spray, int delayMs, CancellationToken cancellation)
    {
        lock (_gate)
        {
            if (cancellation.IsCancellationRequested)
            {
                ReleaseHeld();
                return;
            }
            if (_release != null)
            {
                if (_heldBackend == backend && _pulse == !spray && (_pulse || KeepSprayHeld(eligible))) return;
                ReleaseHeld();
            }
            if (eligible != true) return;
            if (!spray && _lastClick is long last &&
                Stopwatch.GetElapsedTime(last, _now()).TotalMilliseconds < delayMs) return;

            var (down, up) = getActions(backend);
            _heldBackend = backend;
            _release = up;
            _pulse = !spray;
            try { down(); }
            catch { ReleaseHeld(); throw; }
            if (_pulse) _ = FinishPulseAsync(_generation, cancellation);
        }
    }

    private bool KeepSprayHeld(bool? eligible)
    {
        if (eligible == true)
            _sprayMissStart = null;
        else if (eligible == false)
            _sprayMissStart ??= _now();
        // A timeout can expire an existing miss but cannot start one.
        return _sprayMissStart is not long start || Stopwatch.GetElapsedTime(start, _now()) < SprayMissGrace;
    }

    private async Task FinishPulseAsync(long generation, CancellationToken cancellation)
    {
        try { await _delay(20, cancellation).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception ex) { reportError(ex); }
        finally
        {
            lock (_gate)
            {
                if (generation == _generation)
                {
                    try { ReleaseHeld(); }
                    catch (Exception ex) { reportError(ex); }
                }
            }
        }
    }
}
