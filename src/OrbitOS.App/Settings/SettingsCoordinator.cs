using System.Text.Json;
using Nexus.Core.Telemetry;
using Nexus.UI.Telemetry;
using OrbitOS.App.Telemetry;

namespace OrbitOS.App.Settings;

/// <summary>What runs differently after a settings change. Each is called after the live settings changed.</summary>
internal interface ISettingsEffects
{
    /// <summary>The crash-report or usage-statistics consent changed: start or stop them to match.</summary>
    void ReportingChanged();

    /// <summary>The Discord choices changed.</summary>
    void DiscordChanged();

    /// <summary>Who speaks, how loud, or whether at all, changed.</summary>
    void VoiceChanged();

    /// <summary>The overlay choices changed.</summary>
    void OverlayChanged();

    /// <summary>No replay is wanted any more.</summary>
    void ReplaysTurnedOff();

    /// <summary>The keybind backup was turned on or moved.</summary>
    void KeybindBackupChanged();

    /// <summary>The player took something back (see <see cref="SettingsDraft.OptOutsFrom"/>). Raised before the file is written.</summary>
    void OptedOut();
}

/// <summary>
/// Applies a <see cref="SettingsDraft"/> as a whole: what the player takes back stops first, then the file is written
/// once, and only when that worked does the rest take effect. So a save that fails leaves nothing on that is not
/// saved, and nothing running that the player turned off. UI thread only.
/// </summary>
/// <param name="live">The settings the app runs on. Changed in place, because the whole app reads this one object.</param>
/// <param name="trySave">Writes the settings it is given; false when that failed.</param>
/// <param name="effects">What to tell about the changes.</param>
/// <param name="usage">Counts the features switched on or off.</param>
internal sealed class SettingsCoordinator(OrbitOSSettings live, Func<OrbitOSSettings, bool> trySave, ISettingsEffects effects, UsageStats usage)
{
    /// <summary>Applies and saves <paramref name="draft"/>. False: it was not saved, and only its opt-outs are in effect.</summary>
    /// <param name="draft">The settings wanted.</param>
    /// <param name="countToggles">Count the features it switches in the usage statistics, as the Settings dialog does.</param>
    public bool TryApply(SettingsDraft draft, bool countToggles)
    {
        var before = SettingsDraft.From(live);
        var optOuts = draft.OptOutsFrom(before);
        Commit(before, optOuts);
        if (optOuts != before) effects.OptedOut();

        var saved = TrySaveWith(draft);
        if (saved) Commit(optOuts, draft);

        CountFeatures(before, countToggles);
        return saved;
    }

    /// <summary>
    /// Writes the live settings with <paramref name="draft"/> in them, from a copy: background work reads the live
    /// ones, and must not see a consent that may not get saved. Anything stored outside the file belongs here too.
    /// </summary>
    private bool TrySaveWith(SettingsDraft draft)
    {
        OrbitOSSettings copy;
        try
        {
            copy = JsonSerializer.Deserialize<OrbitOSSettings>(JsonSerializer.SerializeToUtf8Bytes(live))!;
        }
        catch (Exception ex)
        {
            Failures.Report("Settings: prepare to save", ex);
            return false;
        }
        draft.ApplyTo(copy);
        return trySave(copy);
    }

    private void Commit(SettingsDraft from, SettingsDraft to)
    {
        to.ApplyTo(live);
        bool Changed<T>(Func<SettingsDraft, T> part) => !EqualityComparer<T>.Default.Equals(part(from), part(to));

        if (Changed(d => (d.CrashReportingEnabled, d.UsageStatsEnabled))) effects.ReportingChanged();
        if (Changed(d => (d.DiscordEnabled, d.DiscordLocationDetail, d.DiscordShowHandle))) effects.DiscordChanged();
        if (Changed(d => (d.VoiceEnabled, d.VoiceEngine, d.VoiceName, d.PhononVoice, d.VoiceVolume))) effects.VoiceChanged();
        if (Changed(d => (d.OverlayEnabled, d.OverlayOnlyWhenGameFocused, d.OverlayAlwaysVisible, d.OverlayShowSeconds, d.OverlayBackgroundOpacity)))
            effects.OverlayChanged();
        if (Changed(AnyReplay) && !AnyReplay(to)) effects.ReplaysTurnedOff();
        if (to.KeybindBackupEnabled && Changed(d => (d.KeybindBackupEnabled, d.KeybindBackupFolder))) effects.KeybindBackupChanged();
    }

    private static bool AnyReplay(SettingsDraft d) => d.SaveReplayOnDeath || d.SaveReplayOnShipKill || d.SaveReplayOnCrimeStat;

    /// <summary>
    /// Counts what is different now, whether or not it was saved. The consents themselves are taken as they are now on
    /// both sides, so opting out sends nothing about this save. Opting in also sends the feature states, as a launch would.
    /// </summary>
    private void CountFeatures(SettingsDraft before, bool countToggles)
    {
        var old = new OrbitOSSettings();
        (before with { CrashReportingEnabled = live.CrashReportingEnabled, UsageStatsEnabled = live.UsageStatsEnabled }).ApplyTo(old);
        var features = FeatureStates.Capture(old);
        if (live.UsageStatsEnabled == true && before.UsageStatsEnabled != true) usage.ReportLaunch(features);
        if (countToggles) usage.ReportChanges(features, FeatureStates.Capture(live));
    }
}
