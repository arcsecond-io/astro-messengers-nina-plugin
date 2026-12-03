namespace AstroMessengers.NINA.Plugin.Api;

/// <summary>
/// Paths on the Arcsecond API (arcsecond-back). Every app is mounted at the URL root. The rig routes,
/// the stream and the acknowledgements are the messengers app's (cloud only): docs/CONTRACT.md.
/// </summary>
public static class AstroMessengersEndpoints {
    // --- Auth (accounts/urls.py) ---
    public const string Login        = "/auth/token/";
    public const string RefreshToken = "/auth/token/refresh/";
    public const string Logout       = "/auth/logout/";

    // --- Rigs (messengers/urls.py) ---
    /// <summary>GET: the user's rigs. POST <c>{name, machine_id, plugin_version, nina_version}</c>: register (or find) this one.</summary>
    public const string Rigs     = "/profiles/{0}/ninarigs/";
    /// <summary>GET, PATCH <c>{name}</c>, DELETE: one rig.</summary>
    public const string Rig      = "/profiles/{0}/ninarigs/{1}/";
    /// <summary>POST <c>{state, detail}</c>: what the rig did with one alert (a NotificationLog row).</summary>
    public const string RigAlert = "/profiles/{0}/ninarigs/{1}/alerts/{2}/";

    // --- The alert stream (messengers, served by the streams router) ---
    /// <summary>GET, text/event-stream: hello, then the rig's alerts as they are queued.</summary>
    public const string AlertStream = "/streams/alerts?rig={0}";
}
