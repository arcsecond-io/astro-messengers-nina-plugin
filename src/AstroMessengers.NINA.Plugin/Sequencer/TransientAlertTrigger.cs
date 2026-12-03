using System;
using System.Collections.Generic;
using System.ComponentModel.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AstroMessengers.NINA.Plugin.Alerts;
using NINA.Astrometry;
using NINA.Core.Model;
using NINA.Core.Utility;
using NINA.Core.Utility.Notification;
using NINA.Core.Utility.WindowService;
using NINA.Equipment.Interfaces;
using NINA.Equipment.Interfaces.Mediator;
using NINA.PlateSolving.Interfaces;
using NINA.Profile.Interfaces;
using NINA.Sequencer.Container;
using NINA.Sequencer.Interfaces.Mediator;
using NINA.Sequencer.SequenceItem;
using NINA.Sequencer.SequenceItem.Platesolving;
using NINA.Sequencer.Trigger;
using NINA.Sequencer.Utility;
using NINA.Sequencer.Validations;
using NINA.WPF.Base.Interfaces.Mediator;
using Newtonsoft.Json;

namespace AstroMessengers.NINA.Plugin.Sequencer;

/// <summary>What the trigger does once the transient is observed.</summary>
public enum ReturnMode {
    /// <summary>Slew back to the interrupted target and plate-solve to center it (NINA's Center).</summary>
    SlewAndCenter = 0,
    /// <summary>Slew back, without plate solving.</summary>
    Slew = 1,
    /// <summary>Stay where the transient was: the next instruction takes the mount where it wants.</summary>
    None = 2,
}

/// <summary>
/// "Observe transient alerts". Put on a container (the sequence's target area, or a target),
/// it arms the rig: while the container runs, each observable alert from Arcsecond interrupts it before
/// its next instruction — or at once, aborting the instruction in progress (the exposure is lost), when
/// <see cref="AbortCurrentInstruction"/> is on. The event is observed with a clone of one of the user's
/// target templates pointed at it; then the trigger brings the mount back to the interrupted target,
/// restarts guiding if it was guiding, and the sequence goes on. What happened goes back to Arcsecond.
/// </summary>
[ExportMetadata("Name", "Observe transient alerts")]
[ExportMetadata("Description", Explanation)]
[ExportMetadata("Icon", "AstroMessengers_TransientSVG")]
[ExportMetadata("Category", "Astro-Messengers.io")]
[Export(typeof(ISequenceTrigger))]
[JsonObject(MemberSerialization.OptIn)]
public sealed class TransientAlertTrigger : SequenceTrigger, IValidatable {
    public const string Explanation =
        "Interrupts the sequence to observe the transients your Astro Messengers alerts send to this NINA, " +
        "with one of your target templates, then returns to the interrupted target.";

    private readonly IProfileService _profileService;
    private readonly ISequenceMediator _sequenceMediator;
    private readonly ITelescopeMediator _telescopeMediator;
    private readonly IGuiderMediator _guiderMediator;
    private readonly IImagingMediator _imagingMediator;
    private readonly IFilterWheelMediator _filterWheelMediator;
    private readonly IDomeMediator _domeMediator;
    private readonly IDomeFollower _domeFollower;
    private readonly IPlateSolverFactory _plateSolverFactory;
    private readonly IWindowServiceFactory _windowServiceFactory;

    private string? _templateName;
    private bool _abortCurrentInstruction;
    private ReturnMode _returnMode = ReturnMode.SlewAndCenter;
    private bool _restartGuiding = true;
    private IList<string> _issues = new List<string>();

    [ImportingConstructor]
    public TransientAlertTrigger(IProfileService profileService, ISequenceMediator sequenceMediator,
                                 ITelescopeMediator telescopeMediator, IGuiderMediator guiderMediator,
                                 IImagingMediator imagingMediator, IFilterWheelMediator filterWheelMediator,
                                 IDomeMediator domeMediator, IDomeFollower domeFollower,
                                 IPlateSolverFactory plateSolverFactory, IWindowServiceFactory windowServiceFactory) {
        _profileService       = profileService;
        _sequenceMediator     = sequenceMediator;
        _telescopeMediator    = telescopeMediator;
        _guiderMediator       = guiderMediator;
        _imagingMediator      = imagingMediator;
        _filterWheelMediator  = filterWheelMediator;
        _domeMediator         = domeMediator;
        _domeFollower         = domeFollower;
        _plateSolverFactory   = plateSolverFactory;
        _windowServiceFactory = windowServiceFactory;
    }

    private TransientAlertTrigger(TransientAlertTrigger copyMe)
        : this(copyMe._profileService, copyMe._sequenceMediator, copyMe._telescopeMediator, copyMe._guiderMediator,
               copyMe._imagingMediator, copyMe._filterWheelMediator, copyMe._domeMediator, copyMe._domeFollower,
               copyMe._plateSolverFactory, copyMe._windowServiceFactory) {
        CopyMetaData(copyMe);
        _templateName            = copyMe._templateName;
        _abortCurrentInstruction = copyMe._abortCurrentInstruction;
        _returnMode              = copyMe._returnMode;
        _restartGuiding          = copyMe._restartGuiding;
    }

    public override object Clone() => new TransientAlertTrigger(this);

    // ---- Settings, saved with the sequence ----

    /// <summary>The name of the target template the events are observed with.</summary>
    [JsonProperty]
    public string? TemplateName {
        get => _templateName;
        set { _templateName = value; RaisePropertyChanged(); RaisePropertyChanged(nameof(TemplateDescription)); Validate(); }
    }

    /// <summary>Interrupt at once, skipping the instruction in progress (the exposure is lost), instead of at the next one.</summary>
    [JsonProperty]
    public bool AbortCurrentInstruction {
        get => _abortCurrentInstruction;
        set { _abortCurrentInstruction = value; RaisePropertyChanged(); }
    }

    [JsonProperty]
    public ReturnMode ReturnMode {
        get => _returnMode;
        set { _returnMode = value; RaisePropertyChanged(); }
    }

    [JsonProperty]
    public bool RestartGuiding {
        get => _restartGuiding;
        set { _restartGuiding = value; RaisePropertyChanged(); }
    }

    /// <summary>
    /// The target templates, by name, for the trigger's picker: those that take at least one exposure.
    /// NINA also lists its empty "Deep Sky Object Instruction Set", which would observe nothing. The
    /// chosen one stays listed even if it no longer qualifies, so the picker can show it (and the issue).
    /// </summary>
    public IReadOnlyList<string> TemplateNames {
        get {
            try {
                return _sequenceMediator.GetDeepSkyObjectContainerTemplates()
                                        .Where(t => TemplateSummary.TakesExposures(t) || t.Name == TemplateName)
                                        .Select(t => t.Name).Distinct().OrderBy(n => n).ToList();
            } catch {
                return Array.Empty<string>();
            }
        }
    }

    /// <summary>
    /// What each transient gets, read from the chosen template ("Slew, center and rotate · 20×60 s L"):
    /// the trigger only points a copy of it at the event, the template sets exposures and filters.
    /// </summary>
    public string TemplateDescription {
        get {
            var template = FindTemplate();
            if (template is null) return "Exposures, filters and counts come from the template: edit or save your own in the Sequencer's Templates tab.";
            var steps = TemplateSummary.Describe(template);
            return string.IsNullOrEmpty(steps) ? "This template does nothing." : $"Each transient gets: {steps}.";
        }
    }

    public IReadOnlyList<ReturnMode> ReturnModes { get; } = new[] { ReturnMode.SlewAndCenter, ReturnMode.Slew, ReturnMode.None };

    public IList<string> Issues { get => _issues; set { _issues = value; RaisePropertyChanged(); } }

    public bool Validate() {
        var issues = new List<string>();
        if (string.IsNullOrWhiteSpace(TemplateName)) {
            issues.Add("Choose the target template the transients are observed with.");
        } else if (FindTemplate() is not { } template) {
            issues.Add($"No target template named \"{TemplateName}\".");
        } else if (!TemplateSummary.TakesExposures(template)) {
            issues.Add($"The template \"{TemplateName}\" takes no exposure: add one (Smart Exposure, Take Exposure…) or choose another template.");
        }
        if (AstroMessengersRuntime.Api is { IsAuthenticated: false }) {
            issues.Add("Sign in to Astro-Messengers.io in Plugins → Installed → Astro-Messengers.io Alerts: no alert reaches this NINA until then.");
        }
        Issues = issues;
        RaisePropertyChanged(nameof(TemplateDescription));  // the template may have been edited since
        return issues.Count == 0;
    }

    // ---- Arming ----

    public override void SequenceBlockInitialize() {
        AstroMessengersRuntime.Arm(this);
        if (AstroMessengersRuntime.Inbox is { } inbox) {
            inbox.AlertWaiting -= OnAlertWaiting;
            inbox.AlertWaiting += OnAlertWaiting;
        }
    }

    public override void SequenceBlockTeardown() {
        AstroMessengersRuntime.Disarm(this);
        if (AstroMessengersRuntime.Inbox is { } inbox) inbox.AlertWaiting -= OnAlertWaiting;
    }

    /// <summary>An alert waits: interrupt now, rather than at the next instruction, when asked to.</summary>
    private void OnAlertWaiting(object? sender, AlertRecord record) {
        if (!AbortCurrentInstruction || AstroMessengersRuntime.IsObserving || Parent is null) return;
        try {
            var root = ItemUtility.GetRootContainer(Parent);
            if (root is null) return;
            Logger.Info($"Astro-Messengers.io: skipping the running instruction to observe {record.Alert.Name}.");
            root.SkipCurrentRunningItems();
        } catch (Exception e) {
            Logger.Warning($"Astro-Messengers.io: could not skip the running instruction: {e.Message}");
        }
    }

    // ---- Running ----

    public override bool ShouldTrigger(ISequenceItem previousItem, ISequenceItem nextItem) =>
        !AstroMessengersRuntime.IsObserving && AstroMessengersRuntime.Inbox?.HasWaiting == true;

    public override async Task Execute(ISequenceContainer context, IProgress<ApplicationStatus> progress, CancellationToken token) {
        var inbox = AstroMessengersRuntime.Inbox;
        var settings = AstroMessengersRuntime.Settings;
        if (inbox is null || settings is null) return;
        if (!AstroMessengersRuntime.TryBeginObserving()) return;

        var interrupted = SafeContextCoordinates(context);
        var wasGuiding = AstroMessengersRuntime.IsGuiding;
        var observedAny = false;
        try {
            while (inbox.NextWaiting() is { } record) {
                token.ThrowIfCancellationRequested();
                var decision = AlertDecision.Decide(record.Alert, settings.Limits, ProfileSite.From(_profileService),
                                                    DateTime.UtcNow, inbox.WasObserved);
                if (!decision.Observe) { inbox.MarkDeclined(record, decision.Detail); continue; }

                var template = FindTemplate();
                if (template is null) {
                    inbox.MarkDeclined(record, string.IsNullOrWhiteSpace(TemplateName)
                        ? "The \"Observe transient alerts\" trigger has no target template."
                        : $"The \"Observe transient alerts\" trigger's template \"{TemplateName}\" no longer exists.");
                    continue;
                }

                DeepSkyObjectContainer target;
                try { target = TransientTargetBuilder.Build(template, record.Alert); }
                catch (Exception e) { inbox.MarkDeclined(record, e.Message); continue; }

                observedAny = true;
                await ObserveAsync(inbox, record, target, context, progress, token).ConfigureAwait(false);
            }
        } finally {
            AstroMessengersRuntime.EndObserving();
        }

        if (observedAny) await ReturnAsync(interrupted, wasGuiding, progress, token).ConfigureAwait(false);
    }

    private async Task ObserveAsync(AlertInbox inbox, AlertRecord record, DeepSkyObjectContainer target,
                                    ISequenceContainer context, IProgress<ApplicationStatus> progress, CancellationToken token) {
        var started = DateTime.UtcNow;
        inbox.MarkObserving(record, $"Observing with the template \"{TemplateName}\".");
        Notification.ShowInformation($"Astro-Messengers.io: observing {record.Alert.Summary}");
        Logger.Info($"Astro-Messengers.io: interrupting the sequence for {record.Alert.Summary} (alert row {record.Alert.LogId}).");
        try {
            // Attached for the context it reads (the root, the observer), not added to the sequence.
            target.AttachNewParent(context);
            await target.Run(progress, token).ConfigureAwait(false);
            var minutes = (DateTime.UtcNow - started).TotalMinutes;
            inbox.MarkObserved(record, $"Observed with the template \"{TemplateName}\" in {minutes:0} min.");
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            inbox.MarkFailed(record, "The sequence was stopped while observing the event.");
            throw;
        } catch (Exception e) {
            Logger.Error(e);
            inbox.MarkFailed(record, $"Stopped while observing: {e.Message}");
        }
    }

    /// <summary>Back to the interrupted target, and guiding again if it was guiding.</summary>
    private async Task ReturnAsync(ContextCoordinates? interrupted, bool wasGuiding, IProgress<ApplicationStatus> progress, CancellationToken token) {
        try {
            if (interrupted?.Coordinates is { } coordinates) {
                switch (ReturnMode) {
                    case ReturnMode.SlewAndCenter:
                        var center = new Center(_profileService, _telescopeMediator, _imagingMediator, _filterWheelMediator,
                                                _guiderMediator, _domeMediator, _domeFollower, _plateSolverFactory, _windowServiceFactory) {
                            Coordinates = new InputCoordinates(coordinates),
                        };
                        await center.Run(progress, token).ConfigureAwait(false);
                        break;
                    case ReturnMode.Slew:
                        await _telescopeMediator.SlewToCoordinatesAsync(coordinates, token).ConfigureAwait(false);
                        break;
                }
            }
            if (wasGuiding && RestartGuiding && ReturnMode != ReturnMode.None) {
                await _guiderMediator.StartGuiding(false, progress, token).ConfigureAwait(false);
            }
        } catch (OperationCanceledException) when (token.IsCancellationRequested) {
            throw;
        } catch (Exception e) {
            // The sequence goes on: its own next slew/center, if any, takes over.
            Logger.Error(e);
            Notification.ShowWarning($"Astro-Messengers.io: could not return to the interrupted target: {e.Message}");
        }
    }

    private static ContextCoordinates? SafeContextCoordinates(ISequenceContainer context) {
        try { return ItemUtility.RetrieveContextCoordinates(context); } catch { return null; }
    }

    private IDeepSkyObjectContainer? FindTemplate() {
        if (string.IsNullOrWhiteSpace(TemplateName)) return null;
        try {
            return _sequenceMediator.GetDeepSkyObjectContainerTemplates()
                                    .FirstOrDefault(t => string.Equals(t.Name, TemplateName, StringComparison.Ordinal));
        } catch {
            return null;
        }
    }

    public override string ToString() =>
        $"Category: {Category}, Item: {nameof(TransientAlertTrigger)}, Template: {TemplateName}, Abort: {AbortCurrentInstruction}, Return: {ReturnMode}";
}
