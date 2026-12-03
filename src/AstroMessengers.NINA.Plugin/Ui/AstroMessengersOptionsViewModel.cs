using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AstroMessengers.NINA.Plugin.Alerts;
using AstroMessengers.NINA.Plugin.Api;
using AstroMessengers.NINA.Plugin.Sequencer;
using AstroMessengers.NINA.Plugin.Settings;
using NINA.Core.Utility;
using NINA.Profile.Interfaces;

namespace AstroMessengers.NINA.Plugin.Ui;

/// <summary>
/// The plugin's settings page: the Astro-Messengers.io account, this rig (its name, the live connection), and the
/// limits an event must meet at this profile's site to interrupt the sequence.
/// </summary>
public sealed partial class AstroMessengersOptionsViewModel : ObservableObject {
    private readonly AstroMessengersApiClient _api;
    private readonly AstroMessengersSettings _settings;
    private readonly AlertStream _stream;
    private readonly IProfileService _profileService;
    private bool _loading;

    [ObservableProperty] private string usernameEntry = "";
    [ObservableProperty] private string passwordEntry = "";   // cleared after each sign-in attempt
    [ObservableProperty] private bool   isSignedIn;
    [ObservableProperty] private string signedInAs = "";
    [ObservableProperty] private string authStatus = "";

    [ObservableProperty] private string rigName = "";
    [ObservableProperty] private string rigStatus = "";
    [ObservableProperty] private string connectionStatus = "";
    [ObservableProperty] private bool   isConnected;

    [ObservableProperty] private bool   receiveAlerts;
    [ObservableProperty] private double minAltitudeDegrees;
    [ObservableProperty] private bool   useCustomHorizon;
    [ObservableProperty] private double maxErrorRadiusArcmin;
    [ObservableProperty] private double maxEventAgeMinutes;
    [ObservableProperty] private bool   observeUpdates;
    [ObservableProperty] private bool   observeTests;
    [ObservableProperty] private string siteStatus = "";

    public AstroMessengersOptionsViewModel(AstroMessengersApiClient api, AstroMessengersSettings settings, AlertStream stream, IProfileService profileService) {
        _api            = api;
        _settings       = settings;
        _stream         = stream;
        _profileService = profileService;
        _api.AccountChanged += (_, _) => OnUi(RefreshAccount);
        _stream.StateChanged += (_, _) => OnUi(RefreshConnection);
        Reload();
    }

    public string VersionLabel => $"v{AstroMessengersApiClient.Version}";

    /// <summary>Reads everything again: at start, and when NINA switches profiles.</summary>
    public void Reload() => OnUi(() => {
        _loading = true;
        try {
            ReceiveAlerts        = _settings.ReceiveAlerts;
            MinAltitudeDegrees   = _settings.MinAltitudeDegrees;
            UseCustomHorizon     = _settings.UseCustomHorizon;
            MaxErrorRadiusArcmin = _settings.MaxErrorRadiusArcmin;
            MaxEventAgeMinutes   = _settings.MaxEventAgeMinutes;
            ObserveUpdates       = _settings.ObserveUpdates;
            ObserveTests         = _settings.ObserveTests;
        } finally {
            _loading = false;
        }
        var site = ProfileSite.From(_profileService);
        SiteStatus = site is null
            ? "This NINA profile has no site: set its latitude and longitude (Options → General → Astrometry), or every event is declined."
            : $"Judged from this profile's site: {site.LatitudeDeg:0.###}°, {site.LongitudeDeg:0.###}°.";
        RefreshAccount();
        RefreshConnection();
    });

    private void RefreshAccount() {
        IsSignedIn = _api.IsAuthenticated;
        SignedInAs = _settings.Username ?? "";
        RigName    = _settings.Account.RigName ?? AlertStream.DefaultRigName();
    }

    private void RefreshConnection() {
        IsConnected = _stream.State == StreamState.Connected;
        ConnectionStatus = _stream.State switch {
            StreamState.Off       => "Not receiving alerts (turned off below).",
            StreamState.SignedOut => "Not receiving alerts: sign in first.",
            _                     => _stream.StatusText,
        };
        RigStatus = string.IsNullOrEmpty(_settings.Account.RigUuid)
            ? "Not registered yet: it registers itself once signed in."
            : "Choose it as a destination of your alerts on astro-messengers.io, or in Night Studio's Transient Sky.";
    }

    // ---- Settings, saved as they change ----

    partial void OnReceiveAlertsChanged(bool value)          { if (_loading) return; _settings.ReceiveAlerts = value; _stream.Update(); }
    partial void OnMinAltitudeDegreesChanged(double value)   { if (!_loading) _settings.MinAltitudeDegrees = value; }
    partial void OnUseCustomHorizonChanged(bool value)       { if (!_loading) _settings.UseCustomHorizon = value; }
    partial void OnMaxErrorRadiusArcminChanged(double value) { if (!_loading) _settings.MaxErrorRadiusArcmin = value; }
    partial void OnMaxEventAgeMinutesChanged(double value)   { if (!_loading) _settings.MaxEventAgeMinutes = value; }
    partial void OnObserveUpdatesChanged(bool value)         { if (!_loading) _settings.ObserveUpdates = value; }
    partial void OnObserveTestsChanged(bool value)           { if (!_loading) _settings.ObserveTests = value; }

    // ---- Commands ----

    [RelayCommand]
    private async Task SignInAsync() {
        var username = UsernameEntry.Trim();
        var password = PasswordEntry;
        PasswordEntry = "";
        if (username.Length == 0 || password.Length == 0) { AuthStatus = "Enter your email (or username) and password."; return; }
        AuthStatus = "Signing in…";
        try {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await _api.LoginAsync(username, password, cts.Token);
            AuthStatus = "";
            UsernameEntry = "";
        } catch (AstroMessengersApiException e) {
            AuthStatus = e.ServerMessage ?? e.Message;
        } catch (Exception e) {
            AuthStatus = $"Astro-Messengers.io could not be reached: {e.Message}";
        }
        RefreshAccount();
    }

    [RelayCommand]
    private async Task SignOutAsync() {
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        await _api.LogoutAsync(cts.Token);
        RefreshAccount();
    }

    [RelayCommand]
    private async Task RenameRigAsync() {
        var name = RigName.Trim();
        var rig = _settings.Account.RigUuid;
        if (name.Length == 0) return;
        if (string.IsNullOrEmpty(rig)) { _settings.Account.RigName = name; RigStatus = "The name is kept: the rig registers with it."; return; }
        try {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await _api.RenameRigAsync(rig, name, cts.Token);
            RigStatus = "Renamed.";
        } catch (Exception e) {
            RigStatus = $"Not renamed: {(e as AstroMessengersApiException)?.ServerMessage ?? e.Message}";
        }
    }

    [RelayCommand]
    private void Reconnect() => _stream.Restart();

    [RelayCommand]
    private void OpenAstroMessengers() => OpenInBrowser("https://astro-messengers.io");

    /// <summary>Astro-Messengers.io's sign-up: the site, with its dialog on the Register tab.</summary>
    [RelayCommand]
    private void OpenRegister() => OpenInBrowser("https://astro-messengers.io/register");

    private static void OpenInBrowser(string url) {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception e) { Logger.Warning($"Astro-Messengers.io: could not open the browser: {e.Message}"); }
    }

    private static void OnUi(Action action) {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }
}
