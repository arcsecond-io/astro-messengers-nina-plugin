using System;
using AstroMessengers.NINA.Plugin.Alerts;
using FluentAssertions;
using NUnit.Framework;

namespace AstroMessengers.NINA.Plugin.Tests;

public class SseParserTests {
    [Test]
    public void Reads_named_events_with_ids_and_ignores_comments() {
        var parser = new SseParser();
        var messages = parser.FeedAll(new[] {
            "event: hello", "data: {\"rig\": {}}", "",
            ": keepalive", "",
            "id: 812", "event: alert", "data: {\"log_id\": 812}", "",
        });
        messages.Should().HaveCount(2);
        messages[0].Should().Be(new SseMessage("hello", "{\"rig\": {}}", null));
        messages[1].Should().Be(new SseMessage("alert", "{\"log_id\": 812}", "812"));
        parser.LastEventId.Should().Be("812");
    }

    [Test]
    public void Joins_data_lines_and_defaults_the_event_name() {
        var messages = new SseParser().FeedAll(new[] { "data:a", "data: b", "" });
        messages.Should().ContainSingle().Which.Should().Be(new SseMessage("message", "a\nb", null));
    }

    [Test]
    public void A_message_without_data_is_not_dispatched_and_does_not_leak_its_name() {
        var messages = new SseParser().FeedAll(new[] { "event: alert", "", "data: x", "" });
        messages.Should().ContainSingle().Which.Event.Should().Be("message");
    }

    [Test]
    public void An_unfinished_message_is_forgotten_on_reset() {
        var parser = new SseParser();
        parser.Feed("event: alert");
        parser.Feed("data: half");
        parser.Reset();
        parser.Feed("").Should().BeNull();
    }
}

public class TransientAlertTests {
    internal const string Frame = """
        {"log_id": 812, "reason": "new", "queued_at": "2026-12-01T21:04:03Z", "expires_at": "2026-12-01T22:04:03Z",
         "alert": {"uuid": "a-1", "filter_uuid": "f-1", "filter_name": "Bright GRBs", "organisation": null},
         "event": {"id": 5, "mission": "swift", "feed": "gcn", "identifier": "1234567", "name": "swift-1234567",
                   "trigger_time": "2026-12-01T21:03:40Z",
                   "equatorial_coordinates": {"right_ascension": 83.633, "declination": 22.0145, "epoch": 2000, "source": null},
                   "error2radius": 0.05, "position_tier": "xrt", "latest_notice_type": "SWIFT_XRT_POSITION",
                   "is_retracted": false, "payload": {}, "latest_magnitude": null}}
        """;

    [Test]
    public void Parses_the_contract_frame() {
        var alert = TransientAlert.Parse(Frame);
        alert.LogId.Should().Be(812);
        alert.FilterName.Should().Be("Bright GRBs");
        alert.Name.Should().Be("swift-1234567");
        alert.EventKey.Should().Be("swift:1234567");
        alert.RaDegrees.Should().BeApproximately(83.633, 1e-9);
        alert.DecDegrees.Should().BeApproximately(22.0145, 1e-9);
        alert.ErrorRadiusDeg.Should().Be(0.05);
        alert.TriggerTimeUtc.Should().Be(new DateTime(2026, 12, 1, 21, 3, 40, DateTimeKind.Utc));
        alert.ExpiresAtUtc.Should().Be(new DateTime(2026, 12, 1, 22, 4, 3, DateTimeKind.Utc));
        alert.LatestMagnitude.Should().BeNull();
        alert.Summary.Should().Be("swift-1234567 (swift) · 3′");
    }

    [Test]
    public void An_event_without_coordinates_has_no_position() {
        var alert = TransientAlert.Parse("""{"log_id": 1, "event": {"mission": "lvk", "identifier": "S1", "equatorial_coordinates": null}}""");
        alert.HasPosition.Should().BeFalse();
        alert.Name.Should().Be("lvk-S1");
    }

    [TestCase("not json")]
    [TestCase("{\"event\": {}}")]
    [TestCase("{\"log_id\": 3}")]
    public void Refuses_what_is_not_an_alert(string data) {
        FluentActions.Invoking(() => TransientAlert.Parse(data)).Should().Throw<FormatException>();
    }
}
