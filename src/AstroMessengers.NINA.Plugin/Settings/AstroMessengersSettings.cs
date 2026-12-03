using System;
using AstroMessengers.NINA.Plugin.Alerts;
using NINA.Profile.Interfaces;

namespace AstroMessengers.NINA.Plugin.Settings;

/// <summary>
/// The plugin's configuration. What belongs to the Arcsecond account (server URL, username, refresh
/// token, the rig) lives in the <see cref="AccountStore"/>, shared by every NINA profile. What belongs
/// to the rig's optics and site (whether alerts are received, the limits an event must meet) lives in
/// the <em>active</em> NINA profile's plugin settings, read at each access so a profile switch is
/// followed. What a sequence does with an alert (template, abort, return) lives on its trigger.
///
/// Authentication: a JWT access/refresh pair from /auth/token/ with client "nina-plugin". The refresh
/// token is stored DPAPI-encrypted; the access token stays in memory. Revoking the plugin's session
/// server-side does not sign the user out of the web apps.
/// </summary>
public sealed class AstroMessengersSettings {
    private const string KeyReceiveAlerts     = "Alerts.Receive";
    private const string KeyMinAltitude       = "Alerts.MinAltitudeDegrees";
    private const string KeyMaxErrorRadius    = "Alerts.MaxErrorRadiusArcmin";
    private const string KeyMaxEventAge       = "Alerts.MaxEventAgeMinutes";
    private const string KeyObserveUpdates    = "Alerts.ObserveUpdates";
    private const string KeyObserveTests      = "Alerts.ObserveTests";
    private const string KeyUseHorizon        = "Alerts.UseCustomHorizon";

    public const string DefaultServerUrl = "https://api.arcsecond.io";

    /// <summary>Sent in every request as <c>X-Astro-Messengers-Client</c> header and on sign-in.</summary>
    public const string ClientType = "nina-plugin";

    private readonly Guid _pluginId;
    private readonly Func<IPluginSettings> _profileStore;

    /// <param name="profileStore">The active NINA profile's plugin settings, asked for at each access.</param>
    public AstroMessengersSettings(Guid pluginId, Func<IPluginSettings> profileStore, AccountStore account) {
        _pluginId     = pluginId;
        _profileStore = profileStore ?? throw new ArgumentNullException(nameof(profileStore));
        Account       = account      ?? throw new ArgumentNullException(nameof(account));
    }

    public AccountStore Account { get; }

    private IPluginSettings Store => _profileStore();

    /// <summary>The Arcsecond API. Only changed for development; shared by every NINA profile.</summary>
    public string ServerUrl {
        get => string.IsNullOrWhiteSpace(Account.ServerUrl) ? DefaultServerUrl : Account.ServerUrl!;
        set => Account.ServerUrl = string.IsNullOrWhiteSpace(value) || value.Trim() == DefaultServerUrl ? null : value.Trim();
    }

    /// <summary>Keep the alert stream open. Off: the rig shows offline, and alerts wait on the server until they expire.</summary>
    public bool ReceiveAlerts {
        get => !Store.TryGetValue(_pluginId, KeyReceiveAlerts, out bool v) || v;  // default true
        set => Store.SetValue(_pluginId, KeyReceiveAlerts, value);
    }

    /// <summary>An event lower than this, now, at this profile's site, is declined.</summary>
    public double MinAltitudeDegrees {
        get => Store.TryGetValue(_pluginId, KeyMinAltitude, out double v) ? Math.Clamp(v, 0, 89) : 25;
        set => Store.SetValue(_pluginId, KeyMinAltitude, Math.Clamp(value, 0, 89));
    }

    /// <summary>Also decline an event below the profile's custom horizon, when it has one.</summary>
    public bool UseCustomHorizon {
        get => !Store.TryGetValue(_pluginId, KeyUseHorizon, out bool v) || v;  // default true
        set => Store.SetValue(_pluginId, KeyUseHorizon, value);
    }

    /// <summary>An event whose error radius is larger than this (arcminutes) is declined: it would not be in the field.</summary>
    public double MaxErrorRadiusArcmin {
        get => Store.TryGetValue(_pluginId, KeyMaxErrorRadius, out double v) && v > 0 ? v : 15;
        set => Store.SetValue(_pluginId, KeyMaxErrorRadius, Math.Max(0.01, value));
    }

    /// <summary>An event older than this (from its trigger time) is declined.</summary>
    public double MaxEventAgeMinutes {
        get => Store.TryGetValue(_pluginId, KeyMaxEventAge, out double v) && v > 0 ? v : 120;
        set => Store.SetValue(_pluginId, KeyMaxEventAge, Math.Max(1, value));
    }

    /// <summary>Observe an event again when an update of it arrives (a better position, a new type).</summary>
    public bool ObserveUpdates {
        get => Store.TryGetValue(_pluginId, KeyObserveUpdates, out bool v) && v;  // default false
        set => Store.SetValue(_pluginId, KeyObserveUpdates, value);
    }

    /// <summary>Observe the example an alert's "Send a test" sends. Off: it is shown and declined.</summary>
    public bool ObserveTests {
        get => Store.TryGetValue(_pluginId, KeyObserveTests, out bool v) && v;  // default false
        set => Store.SetValue(_pluginId, KeyObserveTests, value);
    }

    /// <summary>The limits an event must meet, as they are now.</summary>
    public AlertLimits Limits => new(MinAltitudeDegrees, UseCustomHorizon, MaxErrorRadiusArcmin, MaxEventAgeMinutes,
                                     ObserveUpdates, ObserveTests);

    public string? Username {
        get => string.IsNullOrEmpty(Account.Username) ? null : Account.Username;
        set => Account.Username = string.IsNullOrEmpty(value) ? null : value;
    }

    public string? GetRefreshToken() => SecretProtector.Unprotect(Account.ProtectedRefreshToken);

    public void SetRefreshToken(string? plaintext) {
        Account.ProtectedRefreshToken = string.IsNullOrEmpty(plaintext) ? null : SecretProtector.Protect(plaintext);
    }

    public bool HasRefreshToken() => !string.IsNullOrEmpty(GetRefreshToken());
}
