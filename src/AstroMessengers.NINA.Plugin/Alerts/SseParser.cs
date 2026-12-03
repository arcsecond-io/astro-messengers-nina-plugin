using System.Collections.Generic;
using System.Text;

namespace AstroMessengers.NINA.Plugin.Alerts;

/// <summary>One Server-Sent Events message.</summary>
public sealed record SseMessage(string Event, string Data, string? Id);

/// <summary>
/// Server-Sent Events, line by line (the WHATWG event-stream rules, as much as the alert stream uses):
/// <c>event:</c>, <c>data:</c> (several lines joined by "\n"), <c>id:</c>, comments (<c>:</c>, the
/// keepalives) ignored, a blank line ending a message. A message without data is not dispatched.
/// </summary>
public sealed class SseParser {
    private string? _event;
    private string? _id;
    private readonly StringBuilder _data = new();
    private bool _hasData;

    /// <summary>The last <c>id:</c> seen, kept across messages as the spec says.</summary>
    public string? LastEventId { get; private set; }

    /// <summary>Feeds one line (without its line ending). Returns the message it completes, or null.</summary>
    public SseMessage? Feed(string line) {
        if (line.Length == 0) return Dispatch();
        if (line[0] == ':') return null;

        var colon = line.IndexOf(':');
        var field = colon < 0 ? line : line[..colon];
        var value = colon < 0 ? "" : line[(colon + 1)..];
        if (value.StartsWith(' ')) value = value[1..];

        switch (field) {
            case "event": _event = value; break;
            case "data":
                if (_hasData) _data.Append('\n');
                _data.Append(value);
                _hasData = true;
                break;
            case "id":
                if (!value.Contains('\0')) { _id = value; LastEventId = value; }
                break;
            // "retry" and unknown fields are ignored.
        }
        return null;
    }

    /// <summary>Feeds several lines; returns the messages they complete, in order.</summary>
    public IReadOnlyList<SseMessage> FeedAll(IEnumerable<string> lines) {
        var messages = new List<SseMessage>();
        foreach (var line in lines) {
            if (Feed(line) is { } m) messages.Add(m);
        }
        return messages;
    }

    /// <summary>Forgets a message in progress: a new connection starts clean.</summary>
    public void Reset() {
        _event = null;
        _id = null;
        _data.Clear();
        _hasData = false;
    }

    private SseMessage? Dispatch() {
        if (!_hasData) { _event = null; _id = null; return null; }
        var message = new SseMessage(string.IsNullOrEmpty(_event) ? "message" : _event!, _data.ToString(), _id);
        Reset();
        return message;
    }
}
