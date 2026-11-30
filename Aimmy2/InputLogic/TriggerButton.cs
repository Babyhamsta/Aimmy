using System.Diagnostics;

namespace InputLogic;

internal sealed class TriggerButton(Func<(Action down, Action up)> getActions,
    Action<Exception> reportError, Func<long>? timestamp = null,
    Func<int, CancellationToken, Task>? delay = null)
{
    private readonly object _gate = new();
    private readonly Func<long> _now = timestamp ?? Stopwatch.GetTimestamp;
    private readonly Func<int, CancellationToken, Task> _delay = delay ?? Task.Delay;
    private Action? _release;
    private long _generation;
    private bool _pulse;
    private long? _lastClick;

    internal void Release()
    {
        lock (_gate) ReleaseHeld();
    }

    private void ReleaseHeld()
    {
        var up = _release;
        if (up == null) return;
        _release = null;
        _generation++;
        if (_pulse) _lastClick = _now();
        _pulse = false;
        up();
    }

    internal void Update(bool eligible, bool spray, int delayMs, CancellationToken cancellation)
    {
        lock (_gate)
        {
            if (cancellation.IsCancellationRequested)
            {
                ReleaseHeld();
                return;
            }
            if (!eligible && _release == null) return;
            var (down, up) = getActions();
            if (_release != null)
            {
                if (_release == up && _pulse == !spray && (_pulse || eligible)) return;
                ReleaseHeld();
            }
            if (!eligible) return;
            if (!spray && _lastClick is long last &&
                Stopwatch.GetElapsedTime(last, _now()).TotalMilliseconds < delayMs) return;

            _release = up;
            _pulse = !spray;
            try { down(); }
            catch { ReleaseHeld(); throw; }
            if (_pulse) _ = FinishPulseAsync(_generation, cancellation);
        }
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
