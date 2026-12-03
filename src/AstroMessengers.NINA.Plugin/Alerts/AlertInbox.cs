using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Runtime.CompilerServices;

namespace AstroMessengers.NINA.Plugin.Alerts;

public enum AlertStatus {
    /// <summary>Observable, waiting for a sequence's "Observe transient alerts" trigger.</summary>
    Waiting,
    /// <summary>The trigger interrupted the sequence and is observing it.</summary>
    Observing,
    Observed,
    Declined,
    /// <summary>Started, and stopped by an error or by the sequence being stopped.</summary>
    Failed,
}

/// <summary>One alert this rig received, and what became of it. Shown in the panel.</summary>
public sealed class AlertRecord : INotifyPropertyChanged {
    private AlertStatus _status;
    private string _detail = "";
    private DateTime _updatedAtUtc;

    public AlertRecord(TransientAlert alert, DateTime receivedAtUtc) {
        Alert = alert;
        ReceivedAtUtc = receivedAtUtc;
        _updatedAtUtc = receivedAtUtc;
    }

    public TransientAlert Alert { get; }
    public DateTime ReceivedAtUtc { get; }

    public AlertStatus Status { get => _status; internal set => Set(ref _status, value); }
    public string Detail { get => _detail; internal set => Set(ref _detail, value); }
    public DateTime UpdatedAtUtc { get => _updatedAtUtc; internal set => Set(ref _updatedAtUtc, value); }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null) {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}

/// <summary>Where the inbox sends what the rig did with each alert (docs/CONTRACT.md §5). Never throws, never waits.</summary>
public interface IAlertStateSink {
    void Report(long logId, string state, string detail);
}

/// <summary>
/// The alerts this rig received, in arrival order. Each one is acknowledged at once ("received"), then
/// judged (<see cref="AlertDecision"/>): declined with the reason, or kept waiting for the
/// trigger of a running sequence, which takes the waiting ones in order. Waiting ones that age past the
/// limits, or that the server stops offering, are declined by <see cref="Sweep"/>. A repeat of an alert
/// (the stream sends unacknowledged ones again on reconnect) is ignored. Thread-safe.
/// </summary>
public sealed class AlertInbox {
    public const int HistorySize = 50;

    private readonly object _lock = new();
    private readonly IAlertStateSink _sink;
    private readonly List<AlertRecord> _records = new();
    private readonly HashSet<long> _seen = new();
    private readonly HashSet<string> _observed = new();

    public AlertInbox(IAlertStateSink sink) {
        _sink = sink ?? throw new ArgumentNullException(nameof(sink));
    }

    /// <summary>Raised when an alert starts waiting: a trigger set to abort the current exposure acts on it.</summary>
    public event EventHandler<AlertRecord>? AlertWaiting;

    /// <summary>Raised whenever the list or a status changes; the panel refreshes on it.</summary>
    public event EventHandler? Changed;

    /// <summary>Newest first.</summary>
    public IReadOnlyList<AlertRecord> Records {
        get { lock (_lock) return _records.AsEnumerable().Reverse().ToList(); }
    }

    public bool HasWaiting {
        get { lock (_lock) return _records.Any(r => r.Status == AlertStatus.Waiting); }
    }

    public bool WasObserved(string eventKey) {
        lock (_lock) return _observed.Contains(eventKey);
    }

    /// <summary>
    /// Takes an alert from the stream. Returns its record, or null for a repeat. <paramref name="armed"/>
    /// only changes the words: an observable alert waits either way, so a sequence started a little later
    /// still observes it.
    /// </summary>
    public AlertRecord? Receive(TransientAlert alert, AlertLimits limits, ObservingSite? site, DateTime nowUtc, bool armed) {
        AlertRecord record;
        Decision decision;
        lock (_lock) {
            if (!_seen.Add(alert.LogId)) return null;
            record = new AlertRecord(alert, nowUtc);
            decision = AlertDecision.Decide(alert, limits, site, nowUtc, _observed.Contains);
            if (decision.Observe) {
                record.Status = AlertStatus.Waiting;
                record.Detail = armed
                    ? $"{decision.Detail} Waiting for the sequence's next instruction."
                    : $"{decision.Detail} Waiting for a running sequence with the \"Observe transient alerts\" trigger.";
            } else {
                record.Status = AlertStatus.Declined;
                record.Detail = decision.Detail;
            }
            _records.Add(record);
            if (_records.Count > HistorySize) {
                var drop = _records.FirstOrDefault(r => r.Status is not (AlertStatus.Waiting or AlertStatus.Observing));
                if (drop is not null) _records.Remove(drop);
            }
        }
        _sink.Report(alert.LogId, Api.Models.RigState.Received, decision.Observe ? record.Detail : "");
        if (!decision.Observe) _sink.Report(alert.LogId, Api.Models.RigState.Declined, decision.Detail);
        RaiseChanged();
        if (decision.Observe) {
            try { AlertWaiting?.Invoke(this, record); } catch { /* a listener must not lose the alert */ }
        }
        return record;
    }

    /// <summary>The oldest waiting alert, or null.</summary>
    public AlertRecord? NextWaiting() {
        lock (_lock) return _records.FirstOrDefault(r => r.Status == AlertStatus.Waiting);
    }

    public void MarkObserving(AlertRecord record, string detail) =>
        Move(record, AlertStatus.Observing, detail, Api.Models.RigState.Started);

    public void MarkObserved(AlertRecord record, string detail) {
        lock (_lock) _observed.Add(record.Alert.EventKey);
        Move(record, AlertStatus.Observed, detail, Api.Models.RigState.Done);
    }

    public void MarkDeclined(AlertRecord record, string detail) =>
        Move(record, AlertStatus.Declined, detail, Api.Models.RigState.Declined);

    /// <summary>Stopped while observing. The server hears "done", with what went wrong: the observation did start.</summary>
    public void MarkFailed(AlertRecord record, string detail) =>
        Move(record, AlertStatus.Failed, detail, Api.Models.RigState.Done);

    /// <summary>Declines the waiting alerts that no longer pass the limits (age), or that the server stopped offering.</summary>
    public void Sweep(AlertLimits limits, DateTime nowUtc) {
        List<(AlertRecord Record, string Detail)> stale;
        lock (_lock) {
            stale = _records.Where(r => r.Status == AlertStatus.Waiting)
                            .Select(r => (r, StaleReason(r.Alert, limits, nowUtc)))
                            .Where(x => x.Item2 is not null)
                            .Select(x => (x.r, x.Item2!))
                            .ToList();
        }
        foreach (var (record, detail) in stale) MarkDeclined(record, detail);
    }

    private static string? StaleReason(TransientAlert alert, AlertLimits limits, DateTime nowUtc) {
        if (alert.ExpiresAtUtc is { } expires && nowUtc > expires) {
            return "No running sequence with the \"Observe transient alerts\" trigger took it before the alert's maximum age.";
        }
        if (alert.IsTest) return null;
        var age = nowUtc - alert.EventTimeUtc;
        return age.TotalMinutes > limits.MaxEventAgeMinutes
            ? $"No running sequence with the \"Observe transient alerts\" trigger took it before the event was {AlertDecision.FormatAge(age)} old."
            : null;
    }

    private void Move(AlertRecord record, AlertStatus status, string detail, string state) {
        lock (_lock) {
            record.Status = status;
            record.Detail = detail;
            record.UpdatedAtUtc = DateTime.UtcNow;
        }
        _sink.Report(record.Alert.LogId, state, detail);
        RaiseChanged();
    }

    private void RaiseChanged() {
        try { Changed?.Invoke(this, EventArgs.Empty); } catch { /* the panel must not break the inbox */ }
    }
}
