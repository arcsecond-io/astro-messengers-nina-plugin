using System;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AstroMessengers.NINA.Plugin.Api;
using AstroMessengers.NINA.Plugin.Settings;

namespace AstroMessengers.NINA.Plugin.Alerts;

public enum StreamState {
    /// <summary>"Receive alerts" is off.</summary>
    Off,
    SignedOut,
    Connecting,
    Connected,
    /// <summary>Not connected; trying again after a pause.</summary>
    Waiting,
}

/// <summary>
/// Keeps the rig's alert stream open (docs/CONTRACT.md §4) while the user is signed in and "Receive
/// alerts" is on: registers the rig if needed, connects, hands each <c>alert</c> to the
/// <see cref="AlertInbox"/>, and reconnects after any drop, waiting 2 s, then longer, up to a minute.
/// The server sends a keepalive after 15 s of silence; 45 s without a byte means the connection is dead
/// even if the socket does not know it yet. A 404 means the rig was deleted on the web: it registers
/// again. Every minute it also sweeps the inbox's waiting alerts.
/// </summary>
public sealed class AlertStream : IDisposable {
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(45);

    private readonly AstroMessengersApiClient _api;
    private readonly AstroMessengersSettings _settings;
    private readonly AlertInbox _inbox;
    private readonly Func<ObservingSite?> _site;
    private readonly Func<bool> _armed;
    private readonly string _ninaVersion;
    private readonly object _lock = new();
    private CancellationTokenSource? _cts;
    private Task? _loop;
    private Timer? _sweeper;
    private StreamState _state = StreamState.Off;
    private string _statusText = "";

    public AlertStream(AstroMessengersApiClient api, AstroMessengersSettings settings, AlertInbox inbox,
                       Func<ObservingSite?> site, Func<bool> armed, string ninaVersion) {
        _api         = api;
        _settings    = settings;
        _inbox       = inbox;
        _site        = site;
        _armed       = armed;
        _ninaVersion = ninaVersion;
    }

    public StreamState State { get { lock (_lock) return _state; } }
    public string StatusText { get { lock (_lock) return _statusText; } }
    public DateTime? ConnectedSinceUtc { get; private set; }

    /// <summary>Raised when <see cref="State"/> or <see cref="StatusText"/> changes, on a background thread.</summary>
    public event EventHandler? StateChanged;

    /// <summary>Starts or stops the connection to match the account and the setting. Safe to call any time.</summary>
    public void Update() {
        var wanted = _settings.ReceiveAlerts && _api.IsAuthenticated;
        if (!wanted) {
            Stop();
            SetState(_settings.ReceiveAlerts ? StreamState.SignedOut : StreamState.Off, "");
            return;
        }
        lock (_lock) {
            // A loop that ended by itself (signed out meanwhile) is started again.
            if (_loop is { IsCompleted: false }) return;
            _cts?.Dispose();
            _cts = new CancellationTokenSource();
            var token = _cts.Token;
            _loop = Task.Run(() => RunAsync(token));
            _sweeper ??= new Timer(_ => Sweep(), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));
        }
    }

    /// <summary>Drops the connection and connects again at once (after a rename, a server change…).</summary>
    public void Restart() {
        Stop();
        Update();
    }

    private void Stop() {
        CancellationTokenSource? cts;
        Task? loop;
        lock (_lock) {
            cts = _cts; loop = _loop;
            _cts = null; _loop = null;
        }
        cts?.Cancel();
        try { loop?.Wait(TimeSpan.FromSeconds(3)); } catch { /* cancelled */ }
        cts?.Dispose();
        ConnectedSinceUtc = null;
    }

    private void Sweep() {
        try { _inbox.Sweep(_settings.Limits, DateTime.UtcNow); } catch { /* next minute */ }
    }

    private async Task RunAsync(CancellationToken ct) {
        var backoff = TimeSpan.FromSeconds(2);
        while (!ct.IsCancellationRequested) {
            try {
                if (!_api.IsAuthenticated) { SetState(StreamState.SignedOut, ""); return; }
                SetState(StreamState.Connecting, "Connecting to Astro-Messengers.io…");

                var rig = _settings.Account.RigUuid;
                if (string.IsNullOrEmpty(rig)) {
                    var name = _settings.Account.RigName ?? DefaultRigName();
                    rig = (await _api.RegisterRigAsync(name, _ninaVersion, ct).ConfigureAwait(false)).Uuid;
                }

                using var response = await _api.OpenAlertStreamAsync(rig!, ct).ConfigureAwait(false);
                await using var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                backoff = TimeSpan.FromSeconds(2);
                ConnectedSinceUtc = DateTime.UtcNow;
                SetState(StreamState.Connected, $"Connected as \"{_settings.Account.RigName}\".");
                await ReadAsync(body, ct).ConfigureAwait(false);
                SetState(StreamState.Waiting, "The connection closed. Connecting again…");
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                return;
            } catch (AstroMessengersApiException e) when (e.StatusCode == HttpStatusCode.NotFound) {
                // The rig was deleted on the web, or belongs to another account: register again.
                _settings.Account.RigUuid = null;
                SetState(StreamState.Waiting, "This rig was unknown to Astro-Messengers.io: registering it again…");
                backoff = TimeSpan.FromSeconds(2);
            } catch (AstroMessengersApiException e) when (e.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden) {
                // The stream answers 403 for a token it does not take (it does not say 401): refresh it,
                // which also finds out whether the session was revoked.
                try { await _api.ForceRefreshAsync(ct).ConfigureAwait(false); } catch { /* offline: next round */ }
                if (!_api.IsAuthenticated) { SetState(StreamState.SignedOut, ""); return; }
                SetState(StreamState.Waiting, e.ServerMessage ?? "Astro-Messengers.io refused the connection.");
            } catch (Exception e) {
                SetState(StreamState.Waiting, $"Not connected ({Describe(e)}). Trying again in {(int)backoff.TotalSeconds} s.");
            }
            ConnectedSinceUtc = null;
            try { await Task.Delay(backoff, ct).ConfigureAwait(false); } catch (OperationCanceledException) { return; }
            backoff = TimeSpan.FromSeconds(Math.Min(60, backoff.TotalSeconds * 2));
        }
    }

    private async Task ReadAsync(Stream body, CancellationToken ct) {
        var parser = new SseParser();
        using var reader = new StreamReader(body, Encoding.UTF8);
        while (!ct.IsCancellationRequested) {
            using var silence = CancellationTokenSource.CreateLinkedTokenSource(ct);
            silence.CancelAfter(SilenceLimit);
            string? line;
            try {
                line = await reader.ReadLineAsync(silence.Token).ConfigureAwait(false);
            } catch (OperationCanceledException) when (!ct.IsCancellationRequested) {
                throw new IOException("no keepalive for 45 s");
            }
            if (line is null) return;
            if (parser.Feed(line) is { } message) Handle(message);
        }
    }

    private void Handle(SseMessage message) {
        switch (message.Event) {
            case "alert":
                TransientAlert alert;
                try { alert = TransientAlert.Parse(message.Data); }
                catch (FormatException) { return; }
                _inbox.Receive(alert, _settings.Limits, SafeSite(), DateTime.UtcNow, SafeArmed());
                break;
            case "hello":
                // The rig as the server knows it: its name may have changed on the web.
                try {
                    var name = (string?)Newtonsoft.Json.Linq.JObject.Parse(message.Data)["rig"]?["name"];
                    if (!string.IsNullOrEmpty(name) && name != _settings.Account.RigName) {
                        _settings.Account.RigName = name;
                        SetState(StreamState.Connected, $"Connected as \"{name}\".");
                    }
                } catch { /* only the name */ }
                break;
        }
    }

    private ObservingSite? SafeSite() { try { return _site(); } catch { return null; } }
    private bool SafeArmed() { try { return _armed(); } catch { return false; } }

    internal static string DefaultRigName() {
        var machine = Environment.MachineName;
        return string.IsNullOrWhiteSpace(machine) ? "NINA" : $"NINA on {machine}";
    }

    private static string Describe(Exception e) => e switch {
        AstroMessengersApiException a => a.ServerMessage ?? $"HTTP {(int?)a.StatusCode}",
        System.Net.Http.HttpRequestException h => h.InnerException?.Message ?? h.Message,
        _ => e.Message,
    };

    private void SetState(StreamState state, string text) {
        lock (_lock) {
            if (_state == state && _statusText == text) return;
            _state = state;
            _statusText = text;
        }
        try { StateChanged?.Invoke(this, EventArgs.Empty); } catch { /* the panel must not break the stream */ }
    }

    public void Dispose() {
        Stop();
        _sweeper?.Dispose();
    }
}
