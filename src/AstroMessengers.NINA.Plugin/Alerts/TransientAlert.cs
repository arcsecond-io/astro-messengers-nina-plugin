using System;
using System.Globalization;
using Newtonsoft.Json.Linq;

namespace AstroMessengers.NINA.Plugin.Alerts;

/// <summary>
/// One alert as the stream delivers it (docs/CONTRACT.md §4): a NotificationLog row of this rig, the
/// alert and filter it came from, and the event. Immutable; what the plugin did with it is tracked by
/// <see cref="AlertRecord"/>.
/// </summary>
public sealed class TransientAlert {
    public long      LogId            { get; init; }
    /// <summary>new, update or test.</summary>
    public string    Reason           { get; init; } = "new";
    public DateTime  QueuedAtUtc      { get; init; }
    public DateTime? ExpiresAtUtc     { get; init; }
    public string    AlertUuid        { get; init; } = "";
    public string    FilterName       { get; init; } = "";

    public string    Mission          { get; init; } = "";
    public string    Identifier       { get; init; } = "";
    /// <summary>What a target made from the event is called (swift-…, S240422ed, SN 2026abc…).</summary>
    public string    Name             { get; init; } = "";
    public DateTime? TriggerTimeUtc   { get; init; }
    public double?   RaDegrees        { get; init; }
    public double?   DecDegrees       { get; init; }
    /// <summary>The 90% error radius, in degrees.</summary>
    public double?   ErrorRadiusDeg   { get; init; }
    public bool      IsRetracted      { get; init; }
    public double?   LatestMagnitude  { get; init; }
    public string?   LatestNoticeType { get; init; }

    public bool IsTest   => Reason == "test";
    public bool IsUpdate => Reason == "update";

    /// <summary>One event, whatever its versions: what "already observed" is decided on.</summary>
    public string EventKey => $"{Mission}:{Identifier}";

    public bool HasPosition => RaDegrees is not null && DecDegrees is not null;

    /// <summary>When the event happened, or when its alert was queued if the event says nothing.</summary>
    public DateTime EventTimeUtc => TriggerTimeUtc ?? QueuedAtUtc;

    /// <summary>A short line: "GRB swift-1234567 (Swift) · 1.2′".</summary>
    public string Summary {
        get {
            var radius = ErrorRadiusDeg is { } r ? " · " + Angles.FormatRadius(r) : "";
            var tag = IsTest ? " · example" : IsUpdate ? " · update" : IsRetracted ? " · retracted" : "";
            return $"{Name} ({Mission}){radius}{tag}";
        }
    }

    /// <summary>
    /// Reads the <c>alert</c> frame's data. Throws <see cref="FormatException"/> when it is not an alert:
    /// the stream then skips the frame rather than guess.
    /// </summary>
    public static TransientAlert Parse(string json) {
        JObject o;
        try { o = JObject.Parse(json); } catch (Exception e) { throw new FormatException("Not JSON.", e); }
        var logId = (long?)o["log_id"] ?? throw new FormatException("No log_id.");
        var alert = o["alert"] as JObject ?? new JObject();
        var ev = o["event"] as JObject ?? throw new FormatException("No event.");
        var coordinates = ev["equatorial_coordinates"] as JObject;
        var mission = (string?)ev["mission"] ?? "";
        var identifier = (string?)ev["identifier"] ?? "";
        return new TransientAlert {
            LogId            = logId,
            Reason           = (string?)o["reason"] ?? "new",
            QueuedAtUtc      = Utc(o["queued_at"]) ?? DateTime.UtcNow,
            ExpiresAtUtc     = Utc(o["expires_at"]),
            AlertUuid        = (string?)alert["uuid"] ?? "",
            FilterName       = (string?)alert["filter_name"] ?? "",
            Mission          = mission,
            Identifier       = identifier,
            Name             = NonEmpty((string?)ev["name"]) ?? $"{mission}-{identifier}",
            TriggerTimeUtc   = Utc(ev["trigger_time"]),
            RaDegrees        = Number(coordinates?["right_ascension"]),
            DecDegrees       = Number(coordinates?["declination"]),
            ErrorRadiusDeg   = Number(ev["error2radius"]),
            IsRetracted      = (bool?)ev["is_retracted"] ?? false,
            LatestMagnitude  = Number(ev["latest_magnitude"]),
            LatestNoticeType = NonEmpty((string?)ev["latest_notice_type"]),
        };
    }

    private static string? NonEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static double? Number(JToken? t) => t is null || t.Type == JTokenType.Null ? null
        : t.Type is JTokenType.Float or JTokenType.Integer ? (double)t
        : double.TryParse((string?)t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : null;

    private static DateTime? Utc(JToken? t) {
        if (t is null || t.Type == JTokenType.Null) return null;
        if (t.Type == JTokenType.Date) return ((DateTime)t).ToUniversalTime();
        return DateTimeOffset.TryParse((string?)t, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var d) ? d.UtcDateTime : null;
    }
}

internal static class Angles {
    /// <summary>An error radius in the unit that keeps it readable, as Arcsecond's e-mails write it.</summary>
    public static string FormatRadius(double degrees) =>
        degrees >= 1 ? $"{degrees.ToString("0.##", CultureInfo.InvariantCulture)}°"
        : degrees >= 1.0 / 60 ? $"{(degrees * 60).ToString("0.##", CultureInfo.InvariantCulture)}′"
        : $"{(degrees * 3600).ToString("0.#", CultureInfo.InvariantCulture)}″";
}
