using System.Text.Json;
using Nexus.Core.Secrets;
using Nexus.Core.Telemetry;
using Nexus.UI.Telemetry;
using OrbitOS.App.Telemetry;

namespace OrbitOS.App.Settings;

/// <summary>What runs differently after a settings change. Each is called after the live settings changed.</summary>
internal interface ISettingsEffects
{
    /// <summary>The crash-report or usage-statistics consent changed: start or stop them to match.</summary>
    void ReportingChanged();

    /// <summary>Where Game.log or the telemetry is changed: connect again.</summary>
    void GameSourceChanged();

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

/// <summary>What came of <see cref="SettingsCoordinator.TryApplyAsync"/>.</summary>
/// <param name="Saved">Everything is saved and in effect. False: only the draft's opt-outs are in effect.</param>
/// <param name="Secrets">Why a secret was not stored; <see cref="SecretOutcome.Ok"/> when they all were.</param>
public readonly record struct SettingsApplied(bool Saved, SecretOutcome Secrets);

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
    /// <remarks>The passphrase and the UEX keys are not in the file: a draft that may change them goes to <see cref="TryApplyAsync"/>.</remarks>
    public bool TryApply(SettingsDraft draft, bool countToggles)
    {
        var (before, optOuts) = StopWhatIsTakenBack(draft);
        return Finish(before, optOuts, draft, countToggles, mayWrite: true);
    }

    /// <summary>
    /// The same for a draft that may change the secrets. What the player takes back stops first here too. Then the
    /// secrets are stored, and the file is only written once they all are. A secret that was stored stays stored when a
    /// later step fails; applying the draft again does the rest.
    /// </summary>
    /// <param name="draft">The settings wanted.</param>
    /// <param name="countToggles">As in <see cref="TryApply"/>.</param>
    /// <param name="storeSecrets">Stores the secrets of the draft.</param>
    public async Task<SettingsApplied> TryApplyAsync(SettingsDraft draft, bool countToggles, Func<SettingsDraft, Task<SecretOutcome>> storeSecrets)
    {
        var (before, optOuts) = StopWhatIsTakenBack(draft);
        var secrets = await storeSecrets(draft);
        return new(Finish(before, optOuts, draft, countToggles, mayWrite: secrets == SecretOutcome.Ok), secrets);
    }

    private (SettingsDraft Before, SettingsDraft OptOuts) StopWhatIsTakenBack(SettingsDraft draft)
    {
        var before = SettingsDraft.From(live);
        var optOuts = draft.OptOutsFrom(before);
        Commit(before, optOuts);
        if (optOuts != before) effects.OptedOut();
        return (before, optOuts);
    }

    private bool Finish(SettingsDraft before, SettingsDraft optOuts, SettingsDraft draft, bool countToggles, bool mayWrite)
    {
        var saved = mayWrite && TrySaveWith(draft);
        if (saved) Commit(optOuts, draft);
        CountFeatures(before, countToggles);
        return saved;
    }

    /// <summary>
    /// Writes the live settings with <paramref name="draft"/> in them, from a copy: background work reads the live
    /// ones, and must not see a consent that may not get saved.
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
        if (Changed(d => (d.GameLogPath, d.TelemetryPort))) effects.GameSourceChanged();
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
