using System;
using System.Globalization;

namespace AstroMessengers.NINA.Plugin.Alerts;

/// <summary>The limits an event must meet to be observed: the active profile's (<see cref="Settings.AstroMessengersSettings"/>).</summary>
public sealed record AlertLimits(
    double MinAltitudeDegrees,
    bool   UseCustomHorizon,
    double MaxErrorRadiusArcmin,
    double MaxEventAgeMinutes,
    bool   ObserveUpdates,
    bool   ObserveTests);

/// <summary>Observe or not, and the words for it (they go to the alert's history on Astro-Messengers.io).</summary>
public sealed record Decision(bool Observe, string Detail) {
    public static Decision Yes(string detail) => new(true, detail);
    public static Decision No(string detail) => new(false, detail);
}

/// <summary>
/// Whether this rig observes an event, now. Asked when the alert arrives, and again just before the
/// trigger interrupts the sequence for it (the sky turned, the event aged). Every refusal says why, in
/// words the observer reads in Arcsecond.
/// </summary>
public static class AlertDecision {
    public static Decision Decide(TransientAlert alert, AlertLimits limits, ObservingSite? site, DateTime nowUtc,
                                  Func<string, bool>? alreadyObserved = null) {
        if (alert.IsTest && !limits.ObserveTests) {
            return Decision.No("Example alert: shown in NINA, not observed (\"Observe test alerts\" is off).");
        }
        if (alert.IsRetracted) return Decision.No("The event was retracted.");
        if (alert.IsUpdate && !limits.ObserveUpdates) {
            return Decision.No("An update of an event already sent (\"Observe updates\" is off).");
        }
        if (!alert.HasPosition) return Decision.No("The event has no position.");

        if (alert.ErrorRadiusDeg is { } radius && radius * 60 > limits.MaxErrorRadiusArcmin) {
            return Decision.No($"Error radius {Angles.FormatRadius(radius)} is larger than the {F(limits.MaxErrorRadiusArcmin)}′ limit.");
        }

        if (!alert.IsTest) {
            var age = nowUtc - alert.EventTimeUtc;
            if (age.TotalMinutes > limits.MaxEventAgeMinutes) {
                return Decision.No($"The event is {FormatAge(age)} old, older than the {F(limits.MaxEventAgeMinutes)} min limit.");
            }
        }

        if (site is null) return Decision.No("NINA's profile has no site (latitude and longitude): the altitude is unknown.");
        var (altitude, azimuth) = SkyMath.AltAz(alert.RaDegrees!.Value, alert.DecDegrees!.Value,
                                                site.LatitudeDeg, site.LongitudeDeg, nowUtc);
        if (altitude < limits.MinAltitudeDegrees) {
            return Decision.No($"At {F(altitude)}° altitude, below the {F(limits.MinAltitudeDegrees)}° limit.");
        }
        if (limits.UseCustomHorizon && site.HorizonAltitudeAt?.Invoke(azimuth) is { } horizon && altitude < horizon) {
            return Decision.No($"At {F(altitude)}° altitude, behind the horizon ({F(horizon)}° at azimuth {F(azimuth)}°).");
        }

        if (!alert.IsTest && alreadyObserved?.Invoke(alert.EventKey) == true && !alert.IsUpdate) {
            return Decision.No("This event was already observed by this rig.");
        }
        return Decision.Yes($"Observable: {F(altitude)}° altitude.");
    }

    private static string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);

    internal static string FormatAge(TimeSpan age) =>
        age.TotalHours >= 48 ? $"{(int)age.TotalDays} d"
        : age.TotalMinutes >= 120 ? $"{(int)age.TotalHours} h"
        : $"{(int)Math.Max(0, age.TotalMinutes)} min";
}
