using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AstroMessengers.NINA.Plugin.Alerts;
using FluentAssertions;
using NUnit.Framework;

namespace AstroMessengers.NINA.Plugin.Tests;

public class AlertInboxTests {
    private sealed class Sink : IAlertStateSink {
        public readonly List<(long LogId, string State, string Detail)> Reports = new();
        public void Report(long logId, string state, string detail) => Reports.Add((logId, state, detail));
    }

    private static readonly DateTime Now = new(2026, 12, 1, 22, 0, 0, DateTimeKind.Utc);
    private static readonly AlertLimits Limits = new(25, true, 15, 120, false, false);
    private static readonly ObservingSite Site = new(0, 0);

    private static TransientAlert Alert(long id, string identifier = "42", double dec = 0, DateTime? expires = null) => new() {
        LogId = id, QueuedAtUtc = Now, ExpiresAtUtc = expires, Mission = "swift", Identifier = identifier, Name = $"swift-{identifier}",
        TriggerTimeUtc = Now.AddMinutes(-2), RaDegrees = SkyMath.GreenwichSiderealDegrees(Now), DecDegrees = dec, ErrorRadiusDeg = 0.01,
    };

    [Test]
    public void An_observable_alert_is_acknowledged_and_waits() {
        var sink = new Sink();
        var inbox = new AlertInbox(sink);
        AlertRecord? waiting = null;
        inbox.AlertWaiting += (_, r) => waiting = r;

        var record = inbox.Receive(Alert(1), Limits, Site, Now, armed: false);

        record!.Status.Should().Be(AlertStatus.Waiting);
        record.Detail.Should().Contain("Waiting for a running sequence");
        waiting.Should().BeSameAs(record);
        inbox.HasWaiting.Should().BeTrue();
        sink.Reports.Should().ContainSingle().Which.State.Should().Be("received");
    }

    [Test]
    public void A_declined_alert_is_acknowledged_then_declined_with_the_reason() {
        var sink = new Sink();
        var record = new AlertInbox(sink).Receive(Alert(1, dec: -80), Limits, Site, Now, armed: true);
        record!.Status.Should().Be(AlertStatus.Declined);
        sink.Reports.Select(r => r.State).Should().Equal("received", "declined");
        sink.Reports[1].Detail.Should().Contain("below");
    }

    [Test]
    public void A_repeat_is_ignored() {
        var sink = new Sink();
        var inbox = new AlertInbox(sink);
        inbox.Receive(Alert(1), Limits, Site, Now, true);
        inbox.Receive(Alert(1), Limits, Site, Now, true).Should().BeNull();
        inbox.Records.Should().HaveCount(1);
        sink.Reports.Should().HaveCount(1);
    }

    [Test]
    public void Observing_then_observed_is_reported_and_remembered() {
        var sink = new Sink();
        var inbox = new AlertInbox(sink);
        var record = inbox.Receive(Alert(1), Limits, Site, Now, true)!;
        inbox.NextWaiting().Should().BeSameAs(record);
        inbox.MarkObserving(record, "Observing.");
        inbox.NextWaiting().Should().BeNull();
        inbox.MarkObserved(record, "Observed.");
        inbox.WasObserved("swift:42").Should().BeTrue();
        sink.Reports.Select(r => r.State).Should().Equal("received", "started", "done");

        // The same event in another alert row: already observed.
        inbox.Receive(Alert(2), Limits, Site, Now, true)!.Detail.Should().Contain("already observed");
    }

    [Test]
    public void The_sweep_declines_what_expired_or_aged() {
        var sink = new Sink();
        var inbox = new AlertInbox(sink);
        var expiring = inbox.Receive(Alert(1, "1", expires: Now.AddMinutes(30)), Limits, Site, Now, false)!;
        var aging = inbox.Receive(Alert(2, "2"), Limits, Site, Now, false)!;
        var fresh = inbox.Receive(Alert(3, "3", expires: Now.AddHours(5)), Limits, Site, Now, false)!;

        inbox.Sweep(Limits, Now.AddMinutes(31));
        expiring.Status.Should().Be(AlertStatus.Declined);
        aging.Status.Should().Be(AlertStatus.Waiting);

        inbox.Sweep(Limits, Now.AddMinutes(119));
        aging.Status.Should().Be(AlertStatus.Declined);
        fresh.Status.Should().Be(AlertStatus.Declined);
        aging.Detail.Should().Contain("2 h old");
    }

    [Test]
    public void The_history_keeps_the_waiting_ones() {
        var inbox = new AlertInbox(new Sink());
        var first = inbox.Receive(Alert(0, "w"), Limits, Site, Now, true)!;
        for (var i = 1; i <= AlertInbox.HistorySize + 5; i++) inbox.Receive(Alert(i, $"d{i}", dec: -80), Limits, Site, Now, true);
        inbox.Records.Should().HaveCount(AlertInbox.HistorySize).And.Contain(first);
    }
}

public class AlertStateReporterTests {
    [Test]
    public async Task Sends_in_order_and_retries_until_it_goes_through() {
        var sent = new List<string>();
        var failures = 1;
        using var reporter = new AlertStateReporter((id, state, detail, ct) => {
            if (state == "started" && failures-- > 0) throw new InvalidOperationException("offline");
            lock (sent) sent.Add(state);
            return Task.CompletedTask;
        }, _ => true);
        reporter.Report(1, "received", "");
        reporter.Report(1, "started", "");
        reporter.Report(1, "done", "");

        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (reporter.Pending > 0 && DateTime.UtcNow < deadline) await Task.Delay(50);
        lock (sent) sent.Should().Equal("received", "started", "done");
    }

    [Test]
    public async Task Drops_what_the_server_refuses() {
        var calls = 0;
        using var reporter = new AlertStateReporter((_, _, _, _) => { Interlocked.Increment(ref calls); throw new ArgumentException("gone"); },
                                                    e => e is not ArgumentException);
        reporter.Report(1, "received", "");
        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (reporter.Pending > 0 && DateTime.UtcNow < deadline) await Task.Delay(20);
        reporter.Pending.Should().Be(0);
        calls.Should().Be(1);
    }
}
