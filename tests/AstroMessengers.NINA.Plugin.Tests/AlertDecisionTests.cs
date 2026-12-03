using System;
using AstroMessengers.NINA.Plugin.Alerts;
using FluentAssertions;
using NUnit.Framework;

namespace AstroMessengers.NINA.Plugin.Tests;

public class SkyMathTests {
    [Test]
    public void Sidereal_time_at_J2000() {
        SkyMath.GreenwichSiderealDegrees(new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc))
               .Should().BeApproximately(280.46061837, 1e-4);
    }

    [Test]
    public void A_star_on_the_meridian_at_the_equator_is_at_the_zenith() {
        var now = new DateTime(2026, 12, 1, 22, 0, 0, DateTimeKind.Utc);
        var ra = SkyMath.GreenwichSiderealDegrees(now);
        SkyMath.AltAz(ra, 0, 0, 0, now).Altitude.Should().BeApproximately(90, 1e-6);
    }

    [Test]
    public void The_celestial_pole_stands_at_the_latitude() {
        var now = new DateTime(2026, 12, 1, 3, 17, 0, DateTimeKind.Utc);
        var (alt, az) = SkyMath.AltAz(123, 90, 45, 7, now);
        alt.Should().BeApproximately(45, 1e-6);
        (az < 1e-6 || az > 360 - 1e-6).Should().BeTrue();
    }
}

public class AlertDecisionTests {
    private static readonly DateTime Now = new(2026, 12, 1, 22, 0, 0, DateTimeKind.Utc);
    private static readonly AlertLimits Limits = new(25, true, 15, 120, ObserveUpdates: false, ObserveTests: false);

    // On the meridian at latitude 0: 90° high.
    private static readonly ObservingSite Site = new(0, 0);

    private static TransientAlert Alert(string reason = "new", double? radiusDeg = 0.01, double? ra = null, double dec = 0,
                                        double ageMinutes = 5, bool retracted = false) => new() {
        LogId = 1, Reason = reason, QueuedAtUtc = Now, Mission = "swift", Identifier = "42", Name = "swift-42",
        TriggerTimeUtc = Now.AddMinutes(-ageMinutes), RaDegrees = ra ?? SkyMath.GreenwichSiderealDegrees(Now), DecDegrees = dec,
        ErrorRadiusDeg = radiusDeg, IsRetracted = retracted,
    };

    [Test]
    public void An_observable_event_is_observed() {
        var d = AlertDecision.Decide(Alert(), Limits, Site, Now);
        d.Observe.Should().BeTrue();
        d.Detail.Should().Contain("90° altitude");
    }

    [Test]
    public void Tests_retractions_and_updates_are_declined_by_default() {
        AlertDecision.Decide(Alert("test"), Limits, Site, Now).Should().Match<Decision>(d => !d.Observe && d.Detail.Contains("Example"));
        AlertDecision.Decide(Alert(retracted: true), Limits, Site, Now).Observe.Should().BeFalse();
        AlertDecision.Decide(Alert("update"), Limits, Site, Now).Observe.Should().BeFalse();
        AlertDecision.Decide(Alert("update"), Limits with { ObserveUpdates = true }, Site, Now).Observe.Should().BeTrue();
        AlertDecision.Decide(Alert("test", ageMinutes: 10000), Limits with { ObserveTests = true }, Site, Now).Observe.Should().BeTrue();
    }

    [Test]
    public void A_large_error_box_is_declined_with_its_size() {
        var d = AlertDecision.Decide(Alert(radiusDeg: 1.5), Limits, Site, Now);
        d.Observe.Should().BeFalse();
        d.Detail.Should().Contain("1.5°").And.Contain("15′");
    }

    [Test]
    public void An_unknown_error_radius_does_not_decline() {
        AlertDecision.Decide(Alert(radiusDeg: null), Limits, Site, Now).Observe.Should().BeTrue();
    }

    [Test]
    public void An_old_event_is_declined() {
        var d = AlertDecision.Decide(Alert(ageMinutes: 300), Limits, Site, Now);
        d.Observe.Should().BeFalse();
        d.Detail.Should().Contain("5 h");
    }

    [Test]
    public void A_low_event_is_declined_and_so_is_one_behind_the_horizon() {
        // Dec −80 seen from latitude 0: 10° high on the meridian.
        AlertDecision.Decide(Alert(dec: -80), Limits, Site, Now).Detail.Should().Contain("below the 25° limit");
        var walled = Site with { HorizonAltitudeAt = _ => 95 };
        AlertDecision.Decide(Alert(), Limits, walled, Now).Detail.Should().Contain("behind the horizon");
        AlertDecision.Decide(Alert(), Limits with { UseCustomHorizon = false }, walled, Now).Observe.Should().BeTrue();
    }

    [Test]
    public void No_site_no_altitude() {
        AlertDecision.Decide(Alert(), Limits, null, Now).Detail.Should().Contain("no site");
    }

    [Test]
    public void An_event_already_observed_is_declined_unless_it_is_an_update() {
        AlertDecision.Decide(Alert(), Limits, Site, Now, _ => true).Detail.Should().Contain("already observed");
        AlertDecision.Decide(Alert("update"), Limits with { ObserveUpdates = true }, Site, Now, _ => true).Observe.Should().BeTrue();
    }
}
