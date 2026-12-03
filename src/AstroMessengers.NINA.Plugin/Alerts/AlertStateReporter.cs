using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace AstroMessengers.NINA.Plugin.Alerts;

/// <summary>
/// Sends what the rig did with each alert, in the background and in order (received, then started,
/// then done), retrying while Arcsecond cannot be reached. A report the server refuses outright (a 4xx
/// other than 401/408/429: the row is gone, or not this rig's) is dropped; reports older than two hours
/// are dropped too, since nobody reads them any more. Nothing is kept across NINA restarts.
/// </summary>
public sealed class AlertStateReporter : IAlertStateSink, IDisposable {
    private static readonly TimeSpan MaxAge = TimeSpan.FromHours(2);

    /// <summary>Sends one report; throws on failure. The bool of the exception filter: whether to retry it.</summary>
    public delegate Task SendReport(long logId, string state, string detail, CancellationToken ct);

    private readonly SendReport _send;
    private readonly Func<Exception, bool> _isRetryable;
    private readonly Queue<(long LogId, string State, string Detail, DateTime At)> _queue = new();
    private readonly object _lock = new();
    private readonly SemaphoreSlim _signal = new(0);
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loop;

    public AlertStateReporter(SendReport send, Func<Exception, bool> isRetryable) {
        _send        = send ?? throw new ArgumentNullException(nameof(send));
        _isRetryable = isRetryable ?? throw new ArgumentNullException(nameof(isRetryable));
        _loop        = Task.Run(() => RunAsync(_cts.Token));
    }

    public int Pending { get { lock (_lock) return _queue.Count; } }

    public void Report(long logId, string state, string detail) {
        lock (_lock) _queue.Enqueue((logId, state, detail ?? "", DateTime.UtcNow));
        _signal.Release();
    }

    private async Task RunAsync(CancellationToken ct) {
        var backoff = TimeSpan.FromSeconds(2);
        while (!ct.IsCancellationRequested) {
            try { await _signal.WaitAsync(TimeSpan.FromSeconds(30), ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { return; }

            while (!ct.IsCancellationRequested) {
                (long LogId, string State, string Detail, DateTime At) next;
                lock (_lock) {
                    if (_queue.Count == 0) break;
                    next = _queue.Peek();
                }
                if (DateTime.UtcNow - next.At > MaxAge) { Dequeue(); continue; }
                try {
                    await _send(next.LogId, next.State, next.Detail, ct).ConfigureAwait(false);
                    Dequeue();
                    backoff = TimeSpan.FromSeconds(2);
                } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                    return;
                } catch (Exception e) when (!_isRetryable(e)) {
                    Dequeue();
                } catch {
                    try { await Task.Delay(backoff, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
                    backoff = TimeSpan.FromSeconds(Math.Min(120, backoff.TotalSeconds * 2));
                }
            }
        }
    }

    private void Dequeue() {
        lock (_lock) { if (_queue.Count > 0) _queue.Dequeue(); }
    }

    public void Dispose() {
        _cts.Cancel();
        try { _loop.Wait(TimeSpan.FromSeconds(2)); } catch { /* shutting down */ }
        _cts.Dispose();
    }
}
