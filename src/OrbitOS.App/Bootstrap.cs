using Nexus.Core.Overlay;
using Nexus.Core.Secrets;
using Nexus.Core.Telemetry;
using Nexus.Core.Voice;
using Nexus.UI.Overlay;
using Nexus.UI.Services;
using Nexus.UI.Telemetry;
using OrbitOS.App.Services;
using OrbitOS.App.Services.Replay;
using OrbitOS.App.Settings;
using OrbitOS.App.Telemetry;

namespace OrbitOS.App;

/// <summary>Process-wide services created in <c>Program.Main</c> and read by the Avalonia app.</summary>
public sealed class Bootstrap : ISettingsEffects
{
    private readonly SettingsCoordinator _coordinator;

    /// <summary>Where the settings are saved.</summary>
    public OrbitOSSettingsStore Store { get; }

    /// <summary>The live settings; edited on the UI thread and saved through the Try* methods.</summary>
    public OrbitOSSettings Settings { get; }

    /// <summary>The passphrase and the UEX keys, kept outside <see cref="Settings"/>.</summary>
    public AppSecrets Secrets { get; }

    /// <summary>Opt-in crash reports.</summary>
    public CrashReporting Crash { get; }

    /// <summary>Opt-in anonymous usage statistics; every call is a no-op without consent or in developer mode.</summary>
    public UsageStats Usage { get; }

    /// <summary>The in-game HUD overlay: the Windows implementation, or a no-op elsewhere.</summary>
    public IPanelOverlay Overlay { get; } = WindowsPanelOverlay.Create(ScOverlayContent.GameProcessNames);

    /// <summary>Spoken callouts: Windows SAPI, or a no-op elsewhere.</summary>
    public VoiceService Voice { get; } = Nexus.UI.Services.Voice.VoiceFactory.Create(OrbitOSApp.Identity);

    /// <summary>Saves the NVIDIA or Xbox Game Bar instant replay after a death; a no-op away from Windows.</summary>
    public ReplaySaver Replay { get; } = new(InstantReplay.CreateForPlatform(ScOverlayContent.GameProcessNames));

    /// <summary>Backs Star Citizen's keybinds up to OneDrive (or the folder set in Settings) while that is on.</summary>
    public KeybindBackupMonitor KeybindBackup { get; }

    /// <summary>
    /// Developer mode: the dashboard shows random sample data instead of the game. Not saved (off every launch
    /// unless started with <c>--sample</c>); unavailable when <c>ORBITOS_DEVTOOLS=false</c>.
    /// </summary>
    public bool SampleData
    {
        get => _sampleData && DeveloperToolsAvailable;
        set => _sampleData = value;
    }
    private volatile bool _sampleData;

    /// <summary>Whether developer mode can be turned on in this build (<c>ORBITOS_DEVTOOLS</c>, default on).</summary>
    public static bool DeveloperToolsAvailable { get; } =
        !(Environment.GetEnvironmentVariable("ORBITOS_DEVTOOLS") is { } v && bool.TryParse(v, out var on) && !on);

    /// <param name="store">Where <paramref name="settings"/> came from and are saved to.</param>
    /// <param name="settings">The loaded settings.</param>
    /// <param name="crash">Opt-in crash reports and usage statistics, already started when the player agreed to either.</param>
    /// <param name="vault">Where the passphrase and the UEX keys are kept.</param>
    /// <param name="sampleData">Start in developer mode (sample data).</param>
    public Bootstrap(OrbitOSSettingsStore store, OrbitOSSettings settings, CrashReporting crash, ISecretStore vault, bool sampleData = false)
    {
        Store = store;
        Settings = settings;
        Crash = crash;
        Secrets = new AppSecrets(settings, store, vault);
        _sampleData = sampleData;
        Usage = new UsageStats(() => crash.IsUsageActive && !SampleData);
        _coordinator = new SettingsCoordinator(settings, store.TrySave, this, Usage);
        KeybindBackup = new KeybindBackupMonitor(settings, OrbitOSApp.Identity, ScKeybindSources.For(settings),
            ex => Failures.Report("Keybind backup: run", ex));
        KeybindBackup.Start();

        // The overlay's visibility rule must be in force before it is first shown.
        Overlay.Configure(Settings.Overlay);

        // Apply the saved voice choice up front so the very first callout already uses it.
        Voice.Configure(Settings.Voice);

        Usage.ReportLaunch(FeatureStates.Capture(Settings));
    }

    /// <summary>
    /// Persist the settings after the caller changed them (e.g. the dashboard layout). The player is not waiting for an
    /// answer, so a failure is only told by the main window's bar, which the store raises.
    /// </summary>
    public void Save() => Store.Save(Settings);

    /// <summary>Raised on the UI thread after the player chose another Game.log or telemetry port.</summary>
    public event Action? GameSourceChanged;

    /// <summary>Raised on the UI thread after the Discord choices change.</summary>
    public event Action? DiscordSettingsChanged;

    /// <summary>
    /// Raised on the UI thread when the player took back something OrbitOS may do, with <see cref="Settings"/> already
    /// changed and before they are written, so that what is running can stop at once.
    /// </summary>
    public event Action? OptedOut;

    /// <summary>
    /// Applies the Settings dialog: stores the secrets, then writes the file once. When either fails, only what the
    /// player turned off is in effect (until OrbitOS closes) and everything else is as it was. It can be tried again.
    /// </summary>
    /// <param name="draft">The settings wanted.</param>
    /// <param name="allowUnencrypted">See <see cref="AppSecrets.TryStoreAsync"/>.</param>
    public async Task<SettingsApplied> TryApplyAsync(SettingsDraft draft, bool allowUnencrypted = false)
    {
        var result = await _coordinator.TryApplyAsync(draft, countToggles: true, d => Secrets.TryStoreAsync(d, allowUnencrypted));
        if (result.Saved) Secrets.CleanUpOldCopies();
        return result;
    }

    /// <summary>Saves the answer to the first-run online-lookups prompt. False: only an opt-out in it is in effect, as in <see cref="TryApplyAsync"/>.</summary>
    public bool TryApplyCommunityDataChoice(bool enabled)
        => TryAnswer(SettingsDraft.From(Settings) with { UseCommunityData = enabled, CommunityDataPrompted = true });

    /// <summary>Saves the crash-report choice and starts or stops reporting to match. False: only an opt-out in it is in effect, as in <see cref="TryApplyAsync"/>.</summary>
    public bool TryApplyCrashReportingChoice(bool enabled)
        => TryAnswer(SettingsDraft.From(Settings) with { CrashReportingEnabled = enabled });

    /// <summary>
    /// Saves the usage-statistics choice and starts or stops them to match. Opting in also sends the current feature
    /// states, as a launch would, so they are known without waiting for a restart. False: only an opt-out in it is in effect, as in <see cref="TryApplyAsync"/>.
    /// </summary>
    public bool TryApplyUsageStatsChoice(bool enabled)
        => TryAnswer(SettingsDraft.From(Settings) with { UsageStatsEnabled = enabled });

    /// <summary>
    /// Changes and saves a setting that has its own switch on the dashboard, by the same rules as the Settings dialog.
    /// False: only an opt-out in it is in effect, as in <see cref="TryApplyAsync"/>.
    /// </summary>
    public bool TryChange(Func<SettingsDraft, SettingsDraft> edit) => TryAnswer(edit(SettingsDraft.From(Settings)));

    private bool TryAnswer(SettingsDraft draft) => _coordinator.TryApply(draft, countToggles: false);

    /// <summary>
    /// Puts the overlay where the player dragged it (nulls: back in its default place) and saves that. False: it was
    /// not saved, so it is only there until OrbitOS closes.
    /// </summary>
    public bool TrySaveOverlayPosition(int? x, int? y)
    {
        Settings.Overlay.X = x;
        Settings.Overlay.Y = y;
        Overlay.Configure(Settings.Overlay);
        return Store.TrySave(Settings);
    }

    void ISettingsEffects.ReportingChanged() => Crash.Restart(Settings);

    void ISettingsEffects.GameSourceChanged() => GameSourceChanged?.Invoke();

    void ISettingsEffects.DiscordChanged() => DiscordSettingsChanged?.Invoke();

    void ISettingsEffects.VoiceChanged() => Voice.Configure(Settings.Voice);

    void ISettingsEffects.OverlayChanged()
    {
        Overlay.Configure(Settings.Overlay);
        if (Settings.Overlay.Enabled) Overlay.Show();
        else Overlay.Hide();
    }

    void ISettingsEffects.ReplaysTurnedOff() => UserPrompts.Clear(ReplaySaver.Area);

    // At once rather than at the next check.
    void ISettingsEffects.KeybindBackupChanged() => KeybindBackup.RunAsync().Forget("Keybind backup: after settings change");

    void ISettingsEffects.OptedOut() => OptedOut?.Invoke();
}
