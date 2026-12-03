using System.Collections.Generic;
using System.Linq;
using System.Threading;
using AstroMessengers.NINA.Plugin.Alerts;
using AstroMessengers.NINA.Plugin.Api;
using AstroMessengers.NINA.Plugin.Sequencer;
using AstroMessengers.NINA.Plugin.Settings;

namespace AstroMessengers.NINA.Plugin;

/// <summary>
/// What the plugin's other MEF parts share with <see cref="AstroMessengersPlugin"/>. NINA composes the dock
/// panel and the trigger on its own, without the plugin instance, so they read these; they are set when
/// the plugin initializes, and null before (the panel then says so).
/// </summary>
internal static class AstroMessengersRuntime {
    private static readonly object Lock = new();
    private static readonly List<TransientAlertTrigger> Armed = new();

    public static AstroMessengersApiClient? Api { get; set; }
    public static AstroMessengersSettings? Settings { get; set; }
    public static AlertInbox? Inbox { get; set; }
    public static AlertStream? Stream { get; set; }

    /// <summary>Whether NINA is guiding now, followed from the guider's events (to restart it after an interruption).</summary>
    public static bool IsGuiding { get; set; }

    private static int _observing;

    /// <summary>
    /// One of the plugin's triggers is observing a transient now. One flag for every trigger: the transient's own
    /// instructions run the triggers of the containers above the one it interrupted, and another
    /// trigger of the plugin there must not interrupt it in turn.
    /// </summary>
    public static bool IsObserving => Volatile.Read(ref _observing) == 1;

    /// <summary>Takes the flag; false when another trigger holds it.</summary>
    public static bool TryBeginObserving() => Interlocked.CompareExchange(ref _observing, 1, 0) == 0;

    public static void EndObserving() => Volatile.Write(ref _observing, 0);

    /// <summary>The plugin's triggers in the running sequence. A rig with none is not armed.</summary>
    public static bool IsArmed { get { lock (Lock) return Armed.Count > 0; } }

    public static IReadOnlyList<TransientAlertTrigger> ArmedTriggers { get { lock (Lock) return Armed.ToList(); } }

    public static void Arm(TransientAlertTrigger trigger) { lock (Lock) { if (!Armed.Contains(trigger)) Armed.Add(trigger); } }
    public static void Disarm(TransientAlertTrigger trigger) { lock (Lock) Armed.Remove(trigger); }
}
