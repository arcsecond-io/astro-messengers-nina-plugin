using System;
using System.ComponentModel.Composition;
using System.IO;
using System.Threading.Tasks;
using AstroMessengers.NINA.Plugin.Alerts;
using AstroMessengers.NINA.Plugin.Api;
using AstroMessengers.NINA.Plugin.Sequencer;
using AstroMessengers.NINA.Plugin.Settings;
using AstroMessengers.NINA.Plugin.Ui;
using NINA.Core.Utility;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Plugin;
using NINA.Plugin.Interfaces;
using NINA.Profile.Interfaces;

namespace AstroMessengers.NINA.Plugin;

[Export(typeof(IPluginManifest))]
public sealed class AstroMessengersPlugin : PluginBase {
    private readonly IProfileService _profileService;
    private readonly IGuiderMediator _guiderMediator;

    private AstroMessengersSettings? _settings;
    private AstroMessengersApiClient? _api;
    private AlertStateReporter? _reporter;
    private AlertInbox? _inbox;
    private AlertStream? _stream;
    private AstroMessengersOptionsViewModel? _optionsVm;

    [ImportingConstructor]
    public AstroMessengersPlugin(IProfileService profileService, IGuiderMediator guiderMediator) {
        _profileService = profileService;
        _guiderMediator = guiderMediator;
    }

    /// <summary>Exposed so the auto-discovered DataTemplate ("Astro-Messengers.io Alerts_Options") can bind to it.</summary>
    public AstroMessengersOptionsViewModel? OptionsViewModel => _optionsVm;

    public override Task Initialize() {
        try {
            var pluginId = Guid.Parse(Identifier);
            var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                       "NINA", "PluginData", "AstroMessengers");
            Directory.CreateDirectory(dataDir);

            var account = new AccountStore(Path.Combine(dataDir, "account.json"));
            _settings = new AstroMessengersSettings(pluginId, () => _profileService.ActiveProfile.PluginSettings, account);
            _api      = new AstroMessengersApiClient(_settings);

            var api = _api;
            var settings = _settings;
            _reporter = new AlertStateReporter(
                (logId, state, detail, ct) => {
                    var rig = settings.Account.RigUuid ?? throw new InvalidOperationException("No rig yet.");
                    return api.ReportAlertStateAsync(rig, logId, state, detail, ct);
                },
                e => e is not AstroMessengersApiException { IsRetryable: false } a
                     || a.StatusCode == System.Net.HttpStatusCode.Unauthorized);
            _inbox  = new AlertInbox(_reporter);
            _stream = new AlertStream(_api, _settings, _inbox,
                                      () => ProfileSite.From(_profileService),
                                      () => AstroMessengersRuntime.IsArmed,
                                      CoreUtil.Version);

            AstroMessengersRuntime.Api      = _api;
            AstroMessengersRuntime.Settings = _settings;
            AstroMessengersRuntime.Inbox    = _inbox;
            AstroMessengersRuntime.Stream   = _stream;

            _guiderMediator.GuidingStarted += OnGuidingStarted;
            _guiderMediator.GuidingStopped += OnGuidingStopped;

            _optionsVm = new AstroMessengersOptionsViewModel(_api, _settings, _stream, _profileService);
            _api.AccountChanged += (_, _) => _stream.Update();
            _profileService.ProfileChanged += (_, _) => { _stream.Update(); _optionsVm.Reload(); };
            _stream.Update();
        } catch (Exception ex) {
            Logger.Error(ex);
        }
        return Task.CompletedTask;
    }

    private Task OnGuidingStarted(object sender, EventArgs e) { AstroMessengersRuntime.IsGuiding = true; return Task.CompletedTask; }
    private Task OnGuidingStopped(object sender, EventArgs e) { AstroMessengersRuntime.IsGuiding = false; return Task.CompletedTask; }

    public override Task Teardown() {
        try {
            _guiderMediator.GuidingStarted -= OnGuidingStarted;
            _guiderMediator.GuidingStopped -= OnGuidingStopped;
        } catch { /* closing */ }
        _stream?.Dispose();
        _reporter?.Dispose();
        _api?.Dispose();
        return base.Teardown();
    }
}
