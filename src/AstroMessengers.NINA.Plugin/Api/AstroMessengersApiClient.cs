using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using AstroMessengers.NINA.Plugin.Api.Models;
using AstroMessengers.NINA.Plugin.Settings;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AstroMessengers.NINA.Plugin.Api;

public sealed class AstroMessengersApiException : Exception {
    public HttpStatusCode? StatusCode { get; }
    public bool IsRetryable { get; }

    /// <summary>The human-readable <c>message</c> (or <c>detail</c>) of a JSON error body.</summary>
    public string? ServerMessage { get; }

    public AstroMessengersApiException(string message, HttpStatusCode? code, bool retryable, Exception? inner = null,
                                 string? serverMessage = null)
        : base(message, inner) {
        StatusCode    = code;
        IsRetryable   = retryable;
        ServerMessage = serverMessage;
    }
}

/// <summary>
/// The Arcsecond API, for this plugin: sign-in, the rig, the alert stream and what the rig did with each
/// alert. Long-lived HttpClients (avoids socket-handle exhaustion) on the system TLS stack; certificate
/// validation is never disabled. One client for ordinary calls, one without a timeout for the stream,
/// both behind the same <see cref="AuthHandler"/>.
/// </summary>
public sealed class AstroMessengersApiClient : IDisposable {
    private readonly AstroMessengersSettings _settings;
    private readonly TokenStore _tokens;
    private readonly HttpClient _http;
    private readonly HttpClient _stream;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    /// <summary>The plugin's version, sent in the User-Agent and with the rig.</summary>
    public static readonly string Version =
        typeof(AstroMessengersApiClient).Assembly.GetName().Version?.ToString() ?? "0.0.0.0";

    /// <summary>
    /// Raised when the account changes: signed in, or signed out (by the user, or because the server
    /// rejected the refresh token). Raised on whatever thread made the change.
    /// </summary>
    public event EventHandler? AccountChanged;

    public AstroMessengersApiClient(AstroMessengersSettings settings) {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _tokens   = new TokenStore();
        _http     = NewClient(TimeSpan.FromSeconds(30));
        // The stream stays open all night; the reader's own watchdog notices a silent one.
        _stream   = NewClient(Timeout.InfiniteTimeSpan);
    }

    private HttpClient NewClient(TimeSpan timeout) {
        var inner = new SocketsHttpHandler {
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AutomaticDecompression   = DecompressionMethods.All,
        };
        var auth = new AuthHandler(_tokens, RefreshIfStaleAsync) { InnerHandler = inner };
        var http = new HttpClient(auth) { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd($"AstroMessengers.NINA.Plugin/{Version} (+https://astro-messengers.io)");
        return http;
    }

    private Uri BuildUri(string path) => new(new Uri(_settings.ServerUrl), path);

    private string RequireUsername() =>
        _settings.Username ?? throw new AstroMessengersApiException("Not signed in.", null, retryable: false);

    // ---- Auth ----

    /// <summary>
    /// Exchanges username/password for an access+refresh pair and keeps the refresh token. A refusal
    /// throws an <see cref="AstroMessengersApiException"/> whose <see cref="AstroMessengersApiException.ServerMessage"/>
    /// says, in words for the user, what to do.
    /// </summary>
    public async Task LoginAsync(string username, string password, CancellationToken ct) {
        if (string.IsNullOrEmpty(username)) throw new ArgumentException("username required", nameof(username));
        if (string.IsNullOrEmpty(password)) throw new ArgumentException("password required", nameof(password));

        using var req = NewAuthRequest(AstroMessengersEndpoints.Login, new LoginRequest { Username = username, Password = password });
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) {
            throw new AstroMessengersApiException($"Sign-in refused ({(int)resp.StatusCode})", resp.StatusCode,
                retryable: false, serverMessage: LoginRefusalMessage((int)resp.StatusCode, ParseErrorMessage(body)));
        }
        var pair = JsonConvert.DeserializeObject<TokenPairResponse>(body)
                   ?? throw new AstroMessengersApiException("Empty sign-in response", resp.StatusCode, retryable: false);
        if (!string.Equals(_settings.Username, pair.Username ?? username, StringComparison.OrdinalIgnoreCase)) {
            // Another account: this machine is not one of its rigs yet.
            _settings.Account.RigUuid = null;
        }
        ApplyTokenPair(pair, fallbackUsername: username);
        RaiseAccountChanged();
    }

    /// <summary>What a refused sign-in means for the user (accounts.views.auth).</summary>
    internal static string LoginRefusalMessage(int status, string? detail) => (status, detail) switch {
        (403, "email_not_verified") => "Your email address is not verified yet. Open the link in the email Astro-Messengers.io sent you, then sign in here.",
        (400, _)                    => "Wrong email, username or password.",
        (429, _)                    => "Too many sign-in attempts. Wait a few minutes, then try again.",
        (>= 500, _)                 => "Astro-Messengers.io is not answering right now. Try again in a moment.",
        _                           => detail ?? $"Astro-Messengers.io refused the sign-in ({status}).",
    };

    /// <summary>
    /// Refreshes the access token unless another caller already replaced <paramref name="staleAccess"/>
    /// while this one waited. False when signed out or when the server rejected the refresh token (which
    /// is then forgotten); throws on transient failures, keeping the refresh token.
    /// </summary>
    public async Task<bool> RefreshIfStaleAsync(string? staleAccess, CancellationToken ct) {
        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try {
            if (_tokens.HasFreshAccess() && _tokens.GetAccess() != staleAccess) return true;

            var refresh = _settings.GetRefreshToken();
            if (string.IsNullOrEmpty(refresh)) return false;

            using var req = NewAuthRequest(AstroMessengersEndpoints.RefreshToken, new RefreshRequest { Refresh = refresh });
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
            if (IsRefreshTokenRejected(resp.StatusCode)) {
                _tokens.Clear();
                _settings.SetRefreshToken(null);
                RaiseAccountChanged();
                return false;
            }
            await EnsureSuccessAsync(resp).ConfigureAwait(false);

            var pair = JsonConvert.DeserializeObject<TokenPairResponse>(
                await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
            if (pair is null || string.IsNullOrEmpty(pair.Access)) return false;

            ApplyTokenPair(pair, fallbackUsername: _settings.Username);
            return true;
        } finally {
            _refreshGate.Release();
        }
    }

    /// <summary>Refreshes even if the access token looks fresh: for when the server has just refused it.</summary>
    public Task<bool> ForceRefreshAsync(CancellationToken ct) => RefreshIfStaleAsync(_tokens.GetAccess(), ct);

    /// <summary>The refresh endpoint answers 400 for an expired or revoked token; 401/403 are kept for safety.</summary>
    internal static bool IsRefreshTokenRejected(HttpStatusCode status) =>
        status is HttpStatusCode.BadRequest or HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    /// <summary>Clears stored credentials and tells the back-end to end the session. The rig stays registered.</summary>
    public async Task LogoutAsync(CancellationToken ct) {
        try {
            using var req = NewAuthRequest(AstroMessengersEndpoints.Logout,
                new RefreshRequest { Refresh = _settings.GetRefreshToken() ?? "" });
            var access = _tokens.GetAccess();
            if (!string.IsNullOrEmpty(access)) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
            using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        } catch { /* local cleanup happens unconditionally */ }
        _tokens.Clear();
        _settings.SetRefreshToken(null);
        RaiseAccountChanged();
    }

    public bool IsAuthenticated => _tokens.HasFreshAccess() || _settings.HasRefreshToken();

    private HttpRequestMessage NewAuthRequest(string path, object body) {
        var req = new HttpRequestMessage(HttpMethod.Post, BuildUri(path)) {
            Content = new StringContent(JsonConvert.SerializeObject(body), Encoding.UTF8, "application/json"),
        };
        req.Options.Set(AuthHandler.SkipAuth, true);
        return req;
    }

    private void ApplyTokenPair(TokenPairResponse pair, string? fallbackUsername) {
        if (!string.IsNullOrEmpty(pair.Refresh)) _settings.SetRefreshToken(pair.Refresh);
        if (!string.IsNullOrEmpty(pair.Access)) {
            var expUtc = pair.AccessExp > 0
                ? DateTimeOffset.FromUnixTimeSeconds(pair.AccessExp).UtcDateTime
                : DateTime.UtcNow + TimeSpan.FromSeconds(Math.Max(60, pair.ExpiresIn));
            _tokens.SetAccess(pair.Access, expUtc);
        }
        var u = pair.Username ?? fallbackUsername;
        if (!string.IsNullOrEmpty(u)) _settings.Username = u;
    }

    private void RaiseAccountChanged() {
        try { AccountChanged?.Invoke(this, EventArgs.Empty); } catch { /* a handler must not break auth */ }
    }

    // ---- The rig ----

    /// <summary>
    /// Registers this machine as a rig of the signed-in user, or finds it again (the server keys it on
    /// the machine id), and keeps its uuid and name. Returns the rig.
    /// </summary>
    public async Task<RigResponse> RegisterRigAsync(string name, string ninaVersion, CancellationToken ct) {
        var username = RequireUsername();
        var registration = new RigRegistration {
            Name = name, MachineId = _settings.Account.MachineId, PluginVersion = Version, NinaVersion = ninaVersion,
        };
        var rig = await SendJsonAsync<RigResponse>(HttpMethod.Post,
            string.Format(AstroMessengersEndpoints.Rigs, Uri.EscapeDataString(username)), registration, ct).ConfigureAwait(false);
        _settings.Account.RigUuid = rig.Uuid;
        _settings.Account.RigName = rig.Name;
        return rig;
    }

    /// <summary>Renames this rig.</summary>
    public async Task<RigResponse> RenameRigAsync(string rigUuid, string name, CancellationToken ct) {
        var username = RequireUsername();
        var rig = await SendJsonAsync<RigResponse>(HttpMethod.Patch,
            string.Format(AstroMessengersEndpoints.Rig, Uri.EscapeDataString(username), rigUuid), new { name }, ct).ConfigureAwait(false);
        _settings.Account.RigName = rig.Name;
        return rig;
    }

    /// <summary>Tells Arcsecond what the rig did with one alert. Throws on failure, so the reporter can retry.</summary>
    public async Task ReportAlertStateAsync(string rigUuid, long logId, string state, string detail, CancellationToken ct) {
        var username = RequireUsername();
        var path = string.Format(AstroMessengersEndpoints.RigAlert, Uri.EscapeDataString(username), rigUuid, logId);
        var report = new RigStateReport { State = state, Detail = detail.Length > 500 ? detail[..499] + "…" : detail };
        await SendJsonAsync<JToken>(HttpMethod.Post, path, report, ct).ConfigureAwait(false);
    }

    // ---- The stream ----

    /// <summary>
    /// Opens the rig's alert stream and returns the response once its headers arrived; the caller reads
    /// the body. Throws <see cref="AstroMessengersApiException"/> for a refusal (404: the rig is unknown).
    /// </summary>
    public async Task<HttpResponseMessage> OpenAlertStreamAsync(string rigUuid, CancellationToken ct) {
        var req = new HttpRequestMessage(HttpMethod.Get, BuildUri(string.Format(AstroMessengersEndpoints.AlertStream, Uri.EscapeDataString(rigUuid))));
        req.Headers.Accept.ParseAdd("text/event-stream");
        req.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        var resp = await _stream.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if (!resp.IsSuccessStatusCode) {
            try { await EnsureSuccessAsync(resp).ConfigureAwait(false); } finally { resp.Dispose(); req.Dispose(); }
        }
        return resp;
    }

    // ---- Plumbing ----

    private async Task<T> SendJsonAsync<T>(HttpMethod method, string path, object body, CancellationToken ct) {
        using var req = new HttpRequestMessage(method, BuildUri(path)) {
            // ByteArrayContent: the auth handler can replay it after a 401 and a refresh.
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(body))),
        };
        req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };
        req.Headers.Accept.ParseAdd("application/json");
        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        await EnsureSuccessAsync(resp).ConfigureAwait(false);
        var text = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return JsonConvert.DeserializeObject<T>(text)
               ?? throw new AstroMessengersApiException($"Empty answer from {path}", resp.StatusCode, retryable: true);
    }

    private static async Task EnsureSuccessAsync(HttpResponseMessage resp) {
        if (resp.IsSuccessStatusCode) return;
        var body = string.Empty;
        try { body = await resp.Content.ReadAsStringAsync().ConfigureAwait(false); }
        catch { /* best-effort */ }
        var status = (int)resp.StatusCode;
        var retryable = status is 408 or 425 or 429 or >= 500;
        throw new AstroMessengersApiException(
            $"The server responded {status} {resp.ReasonPhrase}: {Truncate(body, 300)}",
            resp.StatusCode, retryable, serverMessage: ParseErrorMessage(body));
    }

    /// <summary>The <c>message</c> or <c>detail</c> of a JSON error body, or its first field error.</summary>
    internal static string? ParseErrorMessage(string? body) {
        if (string.IsNullOrWhiteSpace(body)) return null;
        try {
            if (JToken.Parse(body) is not JObject o) return null;
            foreach (var key in new[] { "message", "detail", "error" }) {
                if (o[key]?.Type == JTokenType.String) return (string?)o[key];
            }
            foreach (var p in o.Properties()) {
                if (p.Value is JArray { Count: > 0 } a && a[0].Type == JTokenType.String) return $"{p.Name}: {a[0]}";
            }
            return null;
        } catch (JsonException) {
            return null;
        }
    }

    private static string Truncate(string s, int max) =>
        string.IsNullOrEmpty(s) || s.Length <= max ? s : s[..max] + "…";

    public void Dispose() {
        _http.Dispose();
        _stream.Dispose();
    }
}
