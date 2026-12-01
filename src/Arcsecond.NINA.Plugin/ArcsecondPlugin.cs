using System;
using System.ComponentModel.Composition;
using System.IO;
using System.Threading.Tasks;
using Arcsecond.NINA.Plugin.Alerts;
using Arcsecond.NINA.Plugin.Api;
using Arcsecond.NINA.Plugin.Sequencer;
using Arcsecond.NINA.Plugin.Settings;
using Arcsecond.NINA.Plugin.Ui;
using NINA.Core.Utility;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Plugin;
using NINA.Plugin.Interfaces;
using NINA.Profile.Interfaces;

namespace Arcsecond.NINA.Plugin;

[Export(typeof(IPluginManifest))]
public sealed class ArcsecondPlugin : PluginBase {
    private readonly IProfileService _profileService;
    private readonly IGuiderMediator _guiderMediator;

    private ArcsecondSettings? _settings;
    private ArcsecondApiClient? _api;
    private AlertStateReporter? _reporter;
    private AlertInbox? _inbox;
    private AlertStream? _stream;
    private ArcsecondOptionsViewModel? _optionsVm;

    [ImportingConstructor]
    public ArcsecondPlugin(IProfileService profileService, IGuiderMediator guiderMediator) {
        _profileService = profileService;
        _guiderMediator = guiderMediator;
    }

    /// <summary>Exposed so the auto-discovered DataTemplate ("Arcsecond Transient Alerts_Options") can bind to it.</summary>
    public ArcsecondOptionsViewModel? OptionsViewModel => _optionsVm;

    public override Task Initialize() {
        try {
            var pluginId = Guid.Parse(Identifier);
            var dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                       "NINA", "PluginData", "Arcsecond");
            Directory.CreateDirectory(dataDir);

            var account = new AccountStore(Path.Combine(dataDir, "account.json"));
            _settings = new ArcsecondSettings(pluginId, () => _profileService.ActiveProfile.PluginSettings, account);
            _api      = new ArcsecondApiClient(_settings);

            var api = _api;
            var settings = _settings;
            _reporter = new AlertStateReporter(
                (logId, state, detail, ct) => {
                    var rig = settings.Account.RigUuid ?? throw new InvalidOperationException("No rig yet.");
                    return api.ReportAlertStateAsync(rig, logId, state, detail, ct);
                },
                e => e is not ArcsecondApiException { IsRetryable: false } a
                     || a.StatusCode == System.Net.HttpStatusCode.Unauthorized);
            _inbox  = new AlertInbox(_reporter);
            _stream = new AlertStream(_api, _settings, _inbox,
                                      () => ProfileSite.From(_profileService),
                                      () => ArcsecondRuntime.IsArmed,
                                      CoreUtil.Version);

            ArcsecondRuntime.Api      = _api;
            ArcsecondRuntime.Settings = _settings;
            ArcsecondRuntime.Inbox    = _inbox;
            ArcsecondRuntime.Stream   = _stream;

            _guiderMediator.GuidingStarted += OnGuidingStarted;
            _guiderMediator.GuidingStopped += OnGuidingStopped;

            _optionsVm = new ArcsecondOptionsViewModel(_api, _settings, _stream, _profileService);
            _api.AccountChanged += (_, _) => _stream.Update();
            _profileService.ProfileChanged += (_, _) => { _stream.Update(); _optionsVm.Reload(); };
            _stream.Update();
        } catch (Exception ex) {
            Logger.Error(ex);
        }
        return Task.CompletedTask;
    }

    private Task OnGuidingStarted(object sender, EventArgs e) { ArcsecondRuntime.IsGuiding = true; return Task.CompletedTask; }
    private Task OnGuidingStopped(object sender, EventArgs e) { ArcsecondRuntime.IsGuiding = false; return Task.CompletedTask; }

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
