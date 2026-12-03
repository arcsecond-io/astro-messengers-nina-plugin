using System;
using System.Collections.ObjectModel;
using System.ComponentModel.Composition;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using AstroMessengers.NINA.Plugin.Alerts;
using NINA.Equipment.Interfaces.ViewModel;
using NINA.Profile.Interfaces;
using NINA.WPF.Base.ViewModel;

namespace AstroMessengers.NINA.Plugin.Ui;

/// <summary>One alert, as the panel lists it.</summary>
public sealed class AlertRow {
    public AlertRow(AlertRecord record) {
        Summary  = record.Alert.Summary;
        Filter   = string.IsNullOrEmpty(record.Alert.FilterName) ? "" : $"Alert \"{record.Alert.FilterName}\"";
        Status   = record.Status switch {
            AlertStatus.Waiting   => "Waiting",
            AlertStatus.Observing => "Observing",
            AlertStatus.Observed  => "Observed",
            AlertStatus.Declined  => "Declined",
            _                     => "Stopped",
        };
        IsActive = record.Status is AlertStatus.Waiting or AlertStatus.Observing;
        Detail   = record.Detail;
        Time     = record.ReceivedAtUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.InvariantCulture);
    }

    public string Summary { get; }
    public string Filter { get; }
    public string Status { get; }
    public bool IsActive { get; }
    public string Detail { get; }
    public string Time { get; }
}

/// <summary>
/// "Astro-Messengers.io alerts": the live connection, whether a running sequence is armed, and the alerts this rig
/// received tonight with what became of each.
/// </summary>
[Export(typeof(IDockableVM))]
public sealed class AstroMessengersAlertsDockable : DockableVM {
    private string _connection = "The Astro-Messengers.io plugin is starting.";
    private string _armed = "";
    private bool _isConnected;

    [ImportingConstructor]
    public AstroMessengersAlertsDockable(IProfileService profileService) : base(profileService) {
        Title         = "Astro-Messengers.io alerts";
        ImageGeometry = MarkGeometry;
        Application.Current?.Dispatcher.BeginInvoke(Attach);
    }

    /// <summary>A four-pointed spark and its rays, after Astro Messengers' mark, filled as NINA draws its panel icons.</summary>
    internal static readonly GeometryGroup MarkGeometry = CreateMarkGeometry();

    private static GeometryGroup CreateMarkGeometry() {
        var mark = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var data in new[] {
            "M9,6 Q9.9,11.1 15,12 Q9.9,12.9 9,18 Q8.1,12.9 3,12 Q8.1,11.1 9,6 Z",
            "M11.5,9.5 L21.5,2 L22.5,3.2 L12.5,10.6 Z",
            "M13,11 L22,6.5 L22.6,7.8 L13.4,11.9 Z",
        }) {
            mark.Children.Add(Geometry.Parse(data));
        }
        mark.Freeze();
        return mark;
    }

    public ObservableCollection<AlertRow> Alerts { get; } = new();

    public string Connection { get => _connection; private set { _connection = value; RaisePropertyChanged(); } }
    public string Armed { get => _armed; private set { _armed = value; RaisePropertyChanged(); } }
    public bool IsConnected { get => _isConnected; private set { _isConnected = value; RaisePropertyChanged(); } }

    private bool _attached;

    private void Attach() {
        if (_attached) return;
        var inbox = AstroMessengersRuntime.Inbox;
        var stream = AstroMessengersRuntime.Stream;
        if (inbox is null || stream is null) {
            // The plugin initializes after the panels are composed: look again shortly.
            var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            timer.Tick += (_, _) => { timer.Stop(); Attach(); };
            timer.Start();
            return;
        }
        _attached = true;
        inbox.Changed += (_, _) => OnUi(Refresh);
        stream.StateChanged += (_, _) => OnUi(Refresh);
        // "Armed" follows the sequence, which says nothing when it starts or stops: read it every few seconds.
        var poll = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        poll.Tick += (_, _) => RefreshArmed();
        poll.Start();
        Refresh();
    }

    private void Refresh() {
        var inbox = AstroMessengersRuntime.Inbox;
        var stream = AstroMessengersRuntime.Stream;
        if (inbox is null || stream is null) return;
        IsConnected = stream.State == StreamState.Connected;
        Connection = stream.State switch {
            StreamState.Off       => "Not receiving alerts: turned off in Plugins → Installed → Astro-Messengers.io Alerts.",
            StreamState.SignedOut => "Not receiving alerts: sign in in Plugins → Installed → Astro-Messengers.io Alerts.",
            _                     => stream.StatusText,
        };
        Alerts.Clear();
        foreach (var record in inbox.Records) Alerts.Add(new AlertRow(record));
        RefreshArmed();
    }

    private void RefreshArmed() {
        Armed = AstroMessengersRuntime.IsArmed
            ? "Armed: the running sequence holds the \"Observe transient alerts\" trigger."
            : "Not armed: an observable alert waits until a sequence with the \"Observe transient alerts\" trigger runs.";
    }

    private static void OnUi(Action action) {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess()) action();
        else dispatcher.BeginInvoke(action);
    }
}
