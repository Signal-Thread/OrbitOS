using Nexus.Core.Settings;
using Nexus.Core.Voice;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Settings;

/// <summary>
/// Which secrets the player typed or emptied. An empty box says nothing by itself: the key may be unreadable, or still on
/// its way to the store.
/// </summary>
public readonly record struct SecretEdits(bool Passphrase, bool UexAppToken, bool UexSecretKey)
{
    /// <summary>The secrets that differ between two drafts.</summary>
    public static SecretEdits Between(SettingsDraft before, SettingsDraft after)
        => new(before.TelemetryPassphrase != after.TelemetryPassphrase, before.UexAppToken != after.UexAppToken, before.UexSecretKey != after.UexSecretKey);
}

/// <summary>
/// Everything the settings dialog and the first-run prompts edit, as one value that never changes. Each property
/// tidies what it is given (blank is none, numbers are kept in range), so a draft is always fit to be saved and
/// nothing else has to check it. Settings the dialog does not edit are not in it.
/// </summary>
public sealed record SettingsDraft
{
    /// <summary>The longest <see cref="TabFollowDelaySeconds"/>.</summary>
    public const int MaxTabFollowDelaySeconds = 120;

    /// <summary>See <see cref="NexusSettings.CrashReportingEnabled"/>. Null: still not answered.</summary>
    public bool? CrashReportingEnabled { get; init; }

    /// <summary>See <see cref="NexusSettings.UsageStatsEnabled"/>. Null: still not answered.</summary>
    public bool? UsageStatsEnabled { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.UseCommunityData"/>.</summary>
    public bool UseCommunityData { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.CommunityDataPrompted"/>.</summary>
    public bool CommunityDataPrompted { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.ReadPassphraseFromGame"/>.</summary>
    public bool ReadPassphraseFromGame { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.TelemetryPassphrase"/>.</summary>
    public string? TelemetryPassphrase { get; init => field = Tidy(value); }

    /// <summary>See <see cref="OrbitOSSettings.GameLogPath"/>.</summary>
    public string? GameLogPath { get; init => field = Tidy(value); }

    /// <summary>See <see cref="OrbitOSSettings.TelemetryPort"/>.</summary>
    public int TelemetryPort { get; init => field = Math.Clamp(value, 1, 65535); } = ScTelemetryProbe.DefaultPort;

    /// <summary>See <see cref="OrbitOSSettings.ShieldAdvice"/>.</summary>
    public bool ShieldAdvice { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.GameActionsEnabled"/>.</summary>
    public bool GameActionsEnabled { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.SaveReplayOnDeath"/>.</summary>
    public bool SaveReplayOnDeath { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.SaveReplayOnShipKill"/>.</summary>
    public bool SaveReplayOnShipKill { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.SaveReplayOnCrimeStat"/>.</summary>
    public bool SaveReplayOnCrimeStat { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.WatchFabricatorScreen"/>.</summary>
    public bool WatchFabricatorScreen { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.ReadReputationScreen"/>.</summary>
    public bool ReadReputationScreen { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.ReadScannerSignature"/>.</summary>
    public bool ReadScannerSignature { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.ReadRefineryScreen"/>.</summary>
    public bool ReadRefineryScreen { get; init; }
    /// <summary>See <see cref="OrbitOSSettings.ReadContractScreen"/>.</summary>
    public bool ReadContractScreen { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.ReadSalvageDepot"/>.</summary>
    public bool ReadSalvageDepot { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.SpeakAlerts"/>.</summary>
    public bool SpeakAlerts { get; init; }

    /// <summary>See <see cref="OrbitOSSettings.TabFollowOff"/>.</summary>
    public IReadOnlyList<string> TabFollowOff { get; init => field = [.. value.Distinct(StringComparer.Ordinal)]; } = [];

    /// <summary>See <see cref="OrbitOSSettings.TabFollowDelaySeconds"/>.</summary>
    public int TabFollowDelaySeconds { get; init => field = Math.Clamp(value, 0, MaxTabFollowDelaySeconds); }

    /// <summary>See <see cref="UexTradeLogSettings.Enabled"/>.</summary>
    public bool UexEnabled { get; init; }

    /// <summary>See <see cref="UexTradeLogSettings.TestMode"/>.</summary>
    public bool UexTestMode { get; init; }

    /// <summary>See <see cref="UexTradeLogSettings.AppToken"/>.</summary>
    public string? UexAppToken { get; init => field = Tidy(value); }

    /// <summary>See <see cref="UexTradeLogSettings.SecretKey"/>.</summary>
    public string? UexSecretKey { get; init => field = Tidy(value); }

    /// <summary>See <see cref="OrbitOSDiscordSettings.Enabled"/>.</summary>
    public bool DiscordEnabled { get; init; }

    /// <summary>See <see cref="OrbitOSDiscordSettings.LocationDetail"/>.</summary>
    public DiscordLocationDetail DiscordLocationDetail { get; init; }

    /// <summary>See <see cref="OrbitOSDiscordSettings.ShowHandle"/>.</summary>
    public bool DiscordShowHandle { get; init; }

    /// <summary>See <see cref="OverlaySettings.Enabled"/>.</summary>
    public bool OverlayEnabled { get; init; }

    /// <summary>See <see cref="OverlaySettings.OnlyWhenGameFocused"/>.</summary>
    public bool OverlayOnlyWhenGameFocused { get; init; }

    /// <summary>See <see cref="OverlaySettings.AlwaysVisible"/>.</summary>
    public bool OverlayAlwaysVisible { get; init; }

    /// <summary>See <see cref="OverlaySettings.ShowSeconds"/>, which keeps it in range.</summary>
    public int OverlayShowSeconds { get; init => field = new OverlaySettings { ShowSeconds = value }.ShowSeconds; } = OverlaySettings.DefaultShowSeconds;

    /// <summary>See <see cref="OverlaySettings.BackgroundOpacity"/>, which keeps it in range.</summary>
    public double OverlayBackgroundOpacity { get; init => field = new OverlaySettings { BackgroundOpacity = value }.BackgroundOpacity; }

    /// <summary>See <see cref="OrbitOSSettings.OverlayShowsNetwork"/>.</summary>
    public bool OverlayShowsNetwork { get; init; }

    /// <summary>See <see cref="VoiceSettings.Enabled"/>.</summary>
    public bool VoiceEnabled { get; init; }

    /// <summary>See <see cref="VoiceSettings.Engine"/>.</summary>
    public VoiceEngine VoiceEngine { get; init; }

    /// <summary>See <see cref="VoiceSettings.VoiceName"/>.</summary>
    public string? VoiceName { get; init; }

    /// <summary>See <see cref="VoiceSettings.PhononVoice"/>.</summary>
    public string? PhononVoice { get; init; }

    /// <summary>See <see cref="VoiceSettings.Volume"/>.</summary>
    public int VoiceVolume { get; init => field = Math.Clamp(value, 0, 100); }

    /// <summary>See <see cref="KeybindBackupSettings.Enabled"/>.</summary>
    public bool KeybindBackupEnabled { get; init; }

    /// <summary>See <see cref="KeybindBackupSettings.Folder"/>.</summary>
    public string? KeybindBackupFolder { get; init => field = Tidy(value); }

    /// <summary>See <see cref="NexusSettings.AutoDownloadUpdates"/>.</summary>
    public bool AutoDownloadUpdates { get; init; }

    /// <summary>What <paramref name="s"/> says now.</summary>
    public static SettingsDraft From(OrbitOSSettings s) => new()
    {
        CrashReportingEnabled = s.CrashReportingEnabled,
        UsageStatsEnabled = s.UsageStatsEnabled,
        UseCommunityData = s.UseCommunityData,
        CommunityDataPrompted = s.CommunityDataPrompted,
        ReadPassphraseFromGame = s.ReadPassphraseFromGame,
        TelemetryPassphrase = s.TelemetryPassphrase,
        GameLogPath = s.GameLogPath,
        TelemetryPort = s.TelemetryPort,
        ShieldAdvice = s.ShieldAdvice,
        GameActionsEnabled = s.GameActionsEnabled,
        SaveReplayOnDeath = s.SaveReplayOnDeath,
        SaveReplayOnShipKill = s.SaveReplayOnShipKill,
        SaveReplayOnCrimeStat = s.SaveReplayOnCrimeStat,
        WatchFabricatorScreen = s.WatchFabricatorScreen,
        ReadReputationScreen = s.ReadReputationScreen,
        ReadScannerSignature = s.ReadScannerSignature,
        ReadRefineryScreen = s.ReadRefineryScreen,
        ReadContractScreen = s.ReadContractScreen,
        ReadSalvageDepot = s.ReadSalvageDepot,
        SpeakAlerts = s.SpeakAlerts,
        TabFollowOff = s.TabFollowOff,
        TabFollowDelaySeconds = s.TabFollowDelaySeconds,
        UexEnabled = s.UexTradeLog.Enabled,
        UexTestMode = s.UexTradeLog.TestMode,
        UexAppToken = s.UexTradeLog.AppToken,
        UexSecretKey = s.UexTradeLog.SecretKey,
        DiscordEnabled = s.Discord.Enabled,
        DiscordLocationDetail = s.Discord.LocationDetail,
        DiscordShowHandle = s.Discord.ShowHandle,
        OverlayEnabled = s.Overlay.Enabled,
        OverlayOnlyWhenGameFocused = s.Overlay.OnlyWhenGameFocused,
        OverlayAlwaysVisible = s.Overlay.AlwaysVisible,
        OverlayShowSeconds = s.Overlay.ShowSeconds,
        OverlayBackgroundOpacity = s.Overlay.BackgroundOpacity,
        OverlayShowsNetwork = s.OverlayShowsNetwork,
        VoiceEnabled = s.Voice.Enabled,
        VoiceEngine = s.Voice.Engine,
        VoiceName = s.Voice.VoiceName,
        PhononVoice = s.Voice.PhononVoice,
        VoiceVolume = s.Voice.Volume,
        KeybindBackupEnabled = s.KeybindBackup.Enabled,
        KeybindBackupFolder = s.KeybindBackup.Folder,
        AutoDownloadUpdates = s.AutoDownloadUpdates,
    };

    /// <summary>Puts the draft into <paramref name="s"/>, leaving the settings it does not cover alone.</summary>
    public void ApplyTo(OrbitOSSettings s)
    {
        s.CrashReportingEnabled = CrashReportingEnabled;
        s.UsageStatsEnabled = UsageStatsEnabled;
        s.UseCommunityData = UseCommunityData;
        s.CommunityDataPrompted = CommunityDataPrompted;
        s.ReadPassphraseFromGame = ReadPassphraseFromGame;
        s.TelemetryPassphrase = TelemetryPassphrase;
        s.GameLogPath = GameLogPath;
        s.TelemetryPort = TelemetryPort;
        s.ShieldAdvice = ShieldAdvice;
        s.GameActionsEnabled = GameActionsEnabled;
        s.SaveReplayOnDeath = SaveReplayOnDeath;
        s.SaveReplayOnShipKill = SaveReplayOnShipKill;
        s.SaveReplayOnCrimeStat = SaveReplayOnCrimeStat;
        s.WatchFabricatorScreen = WatchFabricatorScreen;
        s.ReadReputationScreen = ReadReputationScreen;
        s.ReadScannerSignature = ReadScannerSignature;
        s.ReadRefineryScreen = ReadRefineryScreen;
        s.ReadContractScreen = ReadContractScreen;
        s.ReadSalvageDepot = ReadSalvageDepot;
        s.SpeakAlerts = SpeakAlerts;
        s.TabFollowOff = [.. TabFollowOff];
        s.TabFollowDelaySeconds = TabFollowDelaySeconds;
        s.UexTradeLog.Enabled = UexEnabled;
        s.UexTradeLog.TestMode = UexTestMode;
        s.UexTradeLog.AppToken = UexAppToken;
        s.UexTradeLog.SecretKey = UexSecretKey;
        s.Discord.Enabled = DiscordEnabled;
        s.Discord.LocationDetail = DiscordLocationDetail;
        s.Discord.ShowHandle = DiscordShowHandle;
        s.Overlay.Enabled = OverlayEnabled;
        s.Overlay.OnlyWhenGameFocused = OverlayOnlyWhenGameFocused;
        s.Overlay.AlwaysVisible = OverlayAlwaysVisible;
        s.Overlay.ShowSeconds = OverlayShowSeconds;
        s.Overlay.BackgroundOpacity = OverlayBackgroundOpacity;
        s.OverlayShowsNetwork = OverlayShowsNetwork;
        s.Voice.Enabled = VoiceEnabled;
        s.Voice.Engine = VoiceEngine;
        s.Voice.VoiceName = VoiceName;
        s.Voice.PhononVoice = PhononVoice;
        s.Voice.Volume = VoiceVolume;
        s.KeybindBackup.Enabled = KeybindBackupEnabled;
        s.KeybindBackup.Folder = KeybindBackupFolder;
        s.AutoDownloadUpdates = AutoDownloadUpdates;
    }

    /// <summary>
    /// <paramref name="before"/> with only what this draft takes away: every switch that lets OrbitOS send, download,
    /// watch, record, speak or act for the player and is off here, a less exact place on Discord, and the UEX keys it removes. Whatever it turns on
    /// or merely changes is left as it was. UEX test mode is the other way round, because turning it off is what
    /// makes the trades count.
    /// </summary>
    public SettingsDraft OptOutsFrom(SettingsDraft before) => before with
    {
        // Declining what was never asked before is an answer too; leaving it unanswered is not.
        CrashReportingEnabled = CrashReportingEnabled == false ? false : before.CrashReportingEnabled,
        UsageStatsEnabled = UsageStatsEnabled == false ? false : before.UsageStatsEnabled,
        UseCommunityData = before.UseCommunityData && UseCommunityData,
        GameActionsEnabled = before.GameActionsEnabled && GameActionsEnabled,
        SaveReplayOnDeath = before.SaveReplayOnDeath && SaveReplayOnDeath,
        SaveReplayOnShipKill = before.SaveReplayOnShipKill && SaveReplayOnShipKill,
        SaveReplayOnCrimeStat = before.SaveReplayOnCrimeStat && SaveReplayOnCrimeStat,
        WatchFabricatorScreen = before.WatchFabricatorScreen && WatchFabricatorScreen,
        ReadReputationScreen = before.ReadReputationScreen && ReadReputationScreen,
        ReadScannerSignature = before.ReadScannerSignature && ReadScannerSignature,
        ReadRefineryScreen = before.ReadRefineryScreen && ReadRefineryScreen,
        ReadContractScreen = before.ReadContractScreen && ReadContractScreen,
        ReadSalvageDepot = before.ReadSalvageDepot && ReadSalvageDepot,
        SpeakAlerts = before.SpeakAlerts && SpeakAlerts,
        UexEnabled = before.UexEnabled && UexEnabled,
        UexTestMode = before.UexTestMode || UexTestMode,
        UexAppToken = UexAppToken is null ? null : before.UexAppToken,
        UexSecretKey = UexSecretKey is null ? null : before.UexSecretKey,
        DiscordEnabled = before.DiscordEnabled && DiscordEnabled,
        DiscordLocationDetail = (DiscordLocationDetail)Math.Min((int)before.DiscordLocationDetail, (int)DiscordLocationDetail),
        DiscordShowHandle = before.DiscordShowHandle && DiscordShowHandle,
        VoiceEnabled = before.VoiceEnabled && VoiceEnabled,
        KeybindBackupEnabled = before.KeybindBackupEnabled && KeybindBackupEnabled,
        AutoDownloadUpdates = before.AutoDownloadUpdates && AutoDownloadUpdates,
    };

    /// <summary>This draft with the passphrase and the UEX keys the player did not edit taken from <paramref name="other"/>.</summary>
    public SettingsDraft WithUneditedSecretsFrom(SettingsDraft other, SecretEdits edits) => this with
    {
        TelemetryPassphrase = (edits.Passphrase ? this : other).TelemetryPassphrase,
        UexAppToken = (edits.UexAppToken ? this : other).UexAppToken,
        UexSecretKey = (edits.UexSecretKey ? this : other).UexSecretKey,
    };

    /// <summary>
    /// The answer an unticked or ticked consent box gives. Left unticked by a player who was never asked
    /// (<paramref name="saved"/> is null), it is not a refusal: they are still to be asked.
    /// </summary>
    public static bool? Answer(bool? saved, bool ticked) => saved is null && !ticked ? null : ticked;

    /// <summary>Only the type's name: the text a record gets by itself would hold the passphrase and the UEX keys.</summary>
    public override string ToString() => nameof(SettingsDraft);

    private static string? Tidy(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();
}
