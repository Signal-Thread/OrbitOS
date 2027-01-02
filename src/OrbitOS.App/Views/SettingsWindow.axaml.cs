using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Nexus.Core.Backup;
using Nexus.Core.Secrets;
using Nexus.Core.Telemetry;
using Nexus.UI.Services;
using Nexus.UI.Views;
using OrbitOS.App.Resources;
using OrbitOS.App.Services.Blueprints;
using OrbitOS.App.Settings;
using OrbitOS.App.Telemetry;
using OrbitOS.App.ViewModels;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Views;

/// <summary>
/// OrbitOS's settings dialog: the Star Citizen page moved out of EDNexus's Settings, plus the shared sections
/// (online lookups, Discord, overlay and voice, keybind backup, updates). Save applies and saves
/// everything at once through <see cref="Bootstrap.TryApplyAsync"/>, and only closes the dialog when that worked; Close discards.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly Bootstrap? _boot;
    private readonly MainWindowViewModel? _main;
    private int _saves;
    private int _gameLogSearch;
    private readonly HashSet<TextBox> _editedSecrets = [];

    /// <summary>For the XAML previewer only.</summary>
    public SettingsWindow() => InitializeComponent();

    /// <param name="boot">The live settings and services.</param>
    /// <param name="main">The main window, told about a developer-mode change.</param>
    public SettingsWindow(Bootstrap boot, MainWindowViewModel main) : this()
    {
        _boot = boot;
        _main = main;
        var s = boot.Settings;

        ReadScPassphraseToggle.IsChecked = s.ReadPassphraseFromGame;
        TelemetryPortBox.Value = s.TelemetryPort;
        TelemetryStatusLine.Text = main.StarCitizen.TelemetryStatus;
        GameLogBox.Text = s.GameLogPath;
        ShowGameLog();
        ShieldAdviceToggle.IsChecked = s.ShieldAdvice;
        GameActionsToggle.IsChecked = s.GameActionsEnabled;
        ReplayToggle.IsChecked = s.SaveReplayOnDeath;
        ReplayShipKillToggle.IsChecked = s.SaveReplayOnShipKill;
        ReplayCrimeStatToggle.IsChecked = s.SaveReplayOnCrimeStat;
        ReplaySettingsButton.IsEnabled = boot.Replay.IsSupported;
        ShowReplayStatus();
        SpeakAlertsToggle.IsChecked = s.SpeakAlerts;
        foreach (var (activity, toggle) in FollowToggles())
            toggle.IsChecked = !s.TabFollowOff.Contains(activity, StringComparer.Ordinal);
        FollowDelayBox.Value = s.TabFollowDelaySeconds;

        CommunityDataToggle.IsChecked = s.UseCommunityData;
        CrashToggle.IsChecked = s.CrashReportingEnabled == true;
        UsageToggle.IsChecked = s.UsageStatsEnabled == true;
        SentryStatus.Text = (s.CrashReportingEnabled == true || s.UsageStatsEnabled == true) && !boot.Crash.IsSdkActive
            ? "This build has no Sentry project configured, so nothing is sent."
            : "";
        SentryStatus.IsVisible = SentryStatus.Text.Length > 0;
        boot.Usage.Count(UsageMetrics.SettingsOpened);

        var canRead = main.StarCitizen.Screen.IsSupported;
        foreach (var (toggle, on, hint, explained) in new[]
                 {
                     (ReputationReaderToggle, s.ReadReputationScreen, ReputationReaderExplained, StarCitizenStrings.ReputationReaderExplained),
                     (FabricatorReaderToggle, s.WatchFabricatorScreen, FabricatorReaderExplained, StarCitizenStrings.FabricatorReaderExplained),
                     (SignatureReaderToggle, s.ReadScannerSignature, SignatureReaderExplained, StarCitizenStrings.SignatureReaderExplained),
                     (RefineryReaderToggle, s.ReadRefineryScreen, RefineryReaderExplained, StarCitizenStrings.RefineryReaderExplained),
                     (ContractReaderToggle, s.ReadContractScreen, ContractReaderExplained, StarCitizenStrings.ContractReaderExplained),
                     (SalvageReaderToggle, s.ReadSalvageDepot, SalvageReaderExplained, StarCitizenStrings.SalvageReaderExplained),
                 })
        {
            toggle.IsChecked = on;
            toggle.IsEnabled = canRead;
            hint.Text = explained;
        }
        ScreenReadingUnsupported.IsVisible = !canRead;

        UexLogToggle.IsChecked = s.UexTradeLog.Enabled;
        UexTestToggle.IsChecked = s.UexTradeLog.TestMode;
        ShowSecrets();
        boot.Secrets.Changed += ShowSecrets;

        DiscordToggle.IsChecked = s.Discord.Enabled;
        DiscordLocationBox.SelectedIndex = (int)s.Discord.LocationDetail;
        DiscordHandleToggle.IsChecked = s.Discord.ShowHandle;
        UpdateDiscordPrivacyEnabled();

        OverlayToggle.IsChecked = s.Overlay.Enabled;
        OverlayGameOnlyToggle.IsChecked = s.Overlay.OnlyWhenGameFocused;
        OverlayAlwaysToggle.IsChecked = s.Overlay.AlwaysVisible;
        OverlaySecondsSlider.Value = s.Overlay.ShowSeconds;
        OverlayOpacitySlider.Value = s.Overlay.BackgroundOpacity * 100;
        MoveOverlayButton.IsEnabled = ResetOverlayPositionButton.IsEnabled = boot.Overlay.IsSupported;
        OverlayNetworkToggle.IsChecked = s.OverlayShowsNetwork;
        VoiceToggle.IsChecked = s.Voice.Enabled;
        VoiceChoice.Load(boot.Voice, s.Voice, "OrbitOS voice callouts are working.");

        KeybindBackupToggle.IsChecked = s.KeybindBackup.Enabled;
        KeybindBackupFolderBox.Text = s.KeybindBackup.Folder;
        KeybindBackupFolderBox.PlaceholderText = OneDrivePaths.BackupFolder(null, OrbitOSApp.Identity)
            ?? "OneDrive not found: choose a folder";
        ShowKeybindBackupStatus();

        AutoDownloadToggle.IsChecked = s.AutoDownloadUpdates;
        VersionLine.Text = "v" + MainWindowViewModel.AppVersion();
        UpdateLine.Text = AutoUpdateService.LastDownloadedPath is { } p ? "Downloaded: " + System.IO.Path.GetFileName(p) : "—";

        DevTab.IsVisible = Bootstrap.DeveloperToolsAvailable;
        SampleDataToggle.IsChecked = boot.SampleData;

        FitToScreen();
    }

    /// <inheritdoc />
    protected override void OnOpened(EventArgs e)
    {
        base.OnOpened(e);
        FitToScreen();
    }

    /// <summary>Opens no taller or wider than the screen; each tab scrolls what doesn't fit.</summary>
    private void FitToScreen()
    {
        WindowFit.FitToScreen(this);
        Height = Math.Min(Height, MaxHeight);
    }

    private async void OnSave(object? sender, RoutedEventArgs e) => await SaveAsync(allowUnencrypted: false);

    /// <summary>The player read that the keys will not be encrypted, and wants them saved all the same.</summary>
    private async void OnSaveUnencrypted(object? sender, RoutedEventArgs e) => await SaveAsync(allowUnencrypted: true);

    private async Task SaveAsync(bool allowUnencrypted)
    {
        // The desktop may be asking for the keyring's password. Saving again meanwhile still stops at once what is turned
        // off, and the last one tells how it ended.
        if (_boot is null) return;
        var thisSave = ++_saves;
        SettingsApplied result;
        try
        {
            result = await _boot.TryApplyAsync(ReadDraft(_boot.Settings), allowUnencrypted, ReadSecretEdits());
        }
        catch (Exception ex)
        {
            Failures.Report("Settings: save", ex);
            result = new(false, SecretOutcome.Failed);
        }
        if (thisSave != _saves) return;

        SaveUnencryptedButton.IsVisible = result.Secrets == SecretOutcome.WouldBeUnencrypted;
        if (result.Secrets != SecretOutcome.Ok)
        {
            SaveProblem.Text = $"Not saved: your keys could not be stored. {AppSecrets.Explain(result.Secrets)} "
                + "What you turned off stays off until OrbitOS closes; your other changes are not in effect. "
                + (result.Secrets == SecretOutcome.WouldBeUnencrypted
                    ? "Start your keyring and press Save again, or save the keys in a plain file that only your user account can read."
                    : "Press Save to try again.");
            SaveProblem.IsVisible = true;
            return;
        }
        if (!result.Saved)
        {
            // Everything stays as the player left it here, so pressing Save again is the retry.
            SaveProblem.Text = "Not saved: OrbitOS could not write its settings file. Anything you stopped it from sending, "
                + "downloading, watching, recording, speaking or doing for you stays stopped until OrbitOS closes; your other changes are not in effect. Check that the disk has room and that "
                + $"{_boot.Store.Path} is not read-only, then press Save again. If that does not help, restart OrbitOS.";
            SaveProblem.IsVisible = true;
            return;
        }
        if (Bootstrap.DeveloperToolsAvailable) _main?.SetSampleData(SampleDataToggle.IsChecked == true);
        Close();
    }

    /// <summary>Fills in the secrets and says where they are kept, or what keeps OrbitOS from reading them.</summary>
    private void ShowSecrets()
    {
        if (_boot is null) return;
        var (secrets, s) = (_boot.Secrets, _boot.Settings);
        foreach (var (box, value) in new[] { (ScPassphraseBox, s.TelemetryPassphrase), (UexTokenBox, s.UexTradeLog.AppToken), (UexKeyBox, s.UexTradeLog.SecretKey) })
        {
            box.IsEnabled = secrets.IsLoaded;
            // What the player typed since it was last filled in stays.
            if (IsEdited(box)) continue;
            box.Text = value;
            box.Tag = value;
        }
        PassphraseStorage.Text = UexKeyStorage.Text = secrets.IsLoaded ? $"Kept in {secrets.Storage}." : "Reading your saved keys…";
        SecretsNotice.Text = secrets.Notice;
        SecretsPanel.IsVisible = secrets.Notice.Length > 0;
        UnlockButton.IsVisible = secrets.Problem != SecretOutcome.Ok && !secrets.NeedsBackupChoice;
        ResetKeyFileButton.IsVisible = secrets.Problem == SecretOutcome.Failed && !secrets.NeedsBackupChoice;
        UseBackupKeysButton.IsVisible = ForgetBackupKeysButton.IsVisible = secrets.NeedsBackupChoice;
        UseBackupKeysButton.Content = secrets.FileDiffersFromStore ? "Use the settings file's keys" : "Use the backup's keys";
        ForgetBackupKeysButton.Content = secrets.FileDiffersFromStore ? "Keep the stored keys" : "Forget them";
        DeleteOldCopiesButton.IsVisible = secrets.OldCopyMayHoldKeys && secrets.Problem == SecretOutcome.Ok && !secrets.NeedsBackupChoice;
    }

    /// <summary>The player changed what the box was filled with, in this save or an earlier one of this window.</summary>
    private bool IsEdited(TextBox box)
    {
        if ((box.Text ?? "") != (box.Tag as string ?? "")) _editedSecrets.Add(box);
        return _editedSecrets.Contains(box);
    }

    private SecretEdits ReadSecretEdits() => new(IsEdited(ScPassphraseBox), IsEdited(UexTokenBox), IsEdited(UexKeyBox));

    private async void OnUnlockSecrets(object? sender, RoutedEventArgs e) => await RepairSecretsAsync(s => s.UnlockAsync());

    private async void OnResetKeyFile(object? sender, RoutedEventArgs e) => await RepairSecretsAsync(s => s.ResetDamagedFileAsync());

    private async void OnUseBackupKeys(object? sender, RoutedEventArgs e) => await RepairSecretsAsync(s => s.ResolveBackupAsync(use: true));

    private async void OnForgetBackupKeys(object? sender, RoutedEventArgs e) => await RepairSecretsAsync(s => s.ResolveBackupAsync(use: false));

    private async void OnDeleteOldCopies(object? sender, RoutedEventArgs e) => await RepairSecretsAsync(s => s.DeleteOldCopiesAsync());

    private async Task RepairSecretsAsync(Func<AppSecrets, Task> repair)
    {
        if (_boot is null) return;
        try
        {
            SecretsPanel.IsEnabled = false;
            var before = _boot.Secrets.Notice;
            await repair(_boot.Secrets);
            if (SecretsPanel.IsVisible && _boot.Secrets.Notice == before) SecretsNotice.Text += " Trying again did not help.";
        }
        catch (Exception ex)
        {
            Failures.Report("Settings: read the secrets", ex);
            SecretsNotice.Text = AppSecrets.Explain(SecretOutcome.Failed);
        }
        finally { SecretsPanel.IsEnabled = true; }
    }

    /// <summary>What the dialog shows now, on every tab.</summary>
    private SettingsDraft ReadDraft(OrbitOSSettings saved) => new()
    {
        CrashReportingEnabled = SettingsDraft.Answer(saved.CrashReportingEnabled, CrashToggle.IsChecked == true),
        UsageStatsEnabled = SettingsDraft.Answer(saved.UsageStatsEnabled, UsageToggle.IsChecked == true),
        UseCommunityData = CommunityDataToggle.IsChecked == true,
        CommunityDataPrompted = true,
        ReadPassphraseFromGame = ReadScPassphraseToggle.IsChecked == true,
        TelemetryPassphrase = ScPassphraseBox.Text,
        GameLogPath = GameLogBox.Text,
        TelemetryPort = (int)(TelemetryPortBox.Value ?? ScTelemetryProbe.DefaultPort),
        ShieldAdvice = ShieldAdviceToggle.IsChecked == true,
        GameActionsEnabled = GameActionsToggle.IsChecked == true,
        SaveReplayOnDeath = ReplayToggle.IsChecked == true,
        SaveReplayOnShipKill = ReplayShipKillToggle.IsChecked == true,
        SaveReplayOnCrimeStat = ReplayCrimeStatToggle.IsChecked == true,
        WatchFabricatorScreen = FabricatorReaderToggle.IsChecked == true,
        ReadReputationScreen = ReputationReaderToggle.IsChecked == true,
        ReadScannerSignature = SignatureReaderToggle.IsChecked == true,
        ReadRefineryScreen = RefineryReaderToggle.IsChecked == true,
        ReadContractScreen = ContractReaderToggle.IsChecked == true,
        ReadSalvageDepot = SalvageReaderToggle.IsChecked == true,
        SpeakAlerts = SpeakAlertsToggle.IsChecked == true,
        TabFollowOff = [.. FollowToggles().Where(t => t.Toggle.IsChecked != true).Select(t => t.Activity)],
        TabFollowDelaySeconds = (int)(FollowDelayBox.Value ?? 0),
        UexEnabled = UexLogToggle.IsChecked == true,
        UexTestMode = UexTestToggle.IsChecked == true,
        UexAppToken = UexTokenBox.Text,
        UexSecretKey = UexKeyBox.Text,
        // An opt-in to send data is never kept alive behind a disabled checkbox: the privacy choices only
        // matter while Discord is on, and are saved as they are shown.
        DiscordEnabled = DiscordToggle.IsChecked == true,
        DiscordLocationDetail = (DiscordLocationDetail)DiscordLocationBox.SelectedIndex,
        DiscordShowHandle = DiscordHandleToggle.IsChecked == true,
        OverlayEnabled = OverlayToggle.IsChecked == true,
        OverlayOnlyWhenGameFocused = OverlayGameOnlyToggle.IsChecked == true,
        OverlayAlwaysVisible = OverlayAlwaysToggle.IsChecked == true,
        OverlayShowSeconds = (int)Math.Round(OverlaySecondsSlider.Value),
        OverlayBackgroundOpacity = OverlayOpacitySlider.Value / 100,
        OverlayShowsNetwork = OverlayNetworkToggle.IsChecked == true,
        VoiceEnabled = VoiceToggle.IsChecked == true,
        VoiceEngine = VoiceChoice.Choice.Engine,
        VoiceName = VoiceChoice.Choice.VoiceName,
        PhononVoice = VoiceChoice.Choice.PhononVoice,
        VoiceVolume = VoiceChoice.Choice.Volume,
        KeybindBackupEnabled = KeybindBackupToggle.IsChecked == true,
        KeybindBackupFolder = KeybindBackupFolderBox.Text,
        AutoDownloadUpdates = AutoDownloadToggle.IsChecked == true,
    };

    private void OnClose(object? sender, RoutedEventArgs e) => Close();

    /// <summary>The tab-follow checkboxes, by activity id.</summary>
    private (string Activity, CheckBox Toggle)[] FollowToggles() =>
    [
        (StarCitizenViewModel.ShipActivity, FollowShipToggle),
        (StarCitizenViewModel.FootActivity, FollowFootToggle),
        (StarCitizenViewModel.CombatActivity, FollowCombatToggle),
        (StarCitizenViewModel.MiningActivity, FollowMiningToggle),
        (StarCitizenViewModel.SalvageActivity, FollowSalvageToggle),
        (StarCitizenViewModel.ScanActivity, FollowScanToggle),
    ];

    private void OnDiscordToggleChanged(object? sender, RoutedEventArgs e) => UpdateDiscordPrivacyEnabled();

    private void UpdateDiscordPrivacyEnabled()
    {
        var enabled = DiscordToggle.IsChecked == true;
        DiscordLocationBox.IsEnabled = enabled;
        DiscordHandleToggle.IsEnabled = enabled;
    }

    /// <summary>The display time only matters for a panel that goes away.</summary>
    private void OnOverlayAlwaysChanged(object? sender, RoutedEventArgs e)
        => OverlaySecondsRow.IsEnabled = OverlayAlwaysToggle.IsChecked != true;

    private void OnMoveOverlayChanged(object? sender, RoutedEventArgs e)
    {
        if (_boot is null) return;
        var on = MoveOverlayButton.IsChecked == true;
        MoveOverlayButton.Content = on ? "Done moving" : "Move overlay";
        _boot.Overlay.SetArrangeMode(on, SaveOverlayPosition);
    }

    private void OnResetOverlayPosition(object? sender, RoutedEventArgs e) => SaveOverlayPosition(null, null);

    private void SaveOverlayPosition(int x, int y) => SaveOverlayPosition((int?)x, y);

    private void SaveOverlayPosition(int? x, int? y)
    {
        if (_boot is null) return;
        OverlayPositionProblem.IsVisible = !_boot.TrySaveOverlayPosition(x, y);
    }

    /// <inheritdoc />
    protected override void OnClosed(EventArgs e)
    {
        // While it can be dragged the overlay is not click-through; never leave it so over the game.
        if (MoveOverlayButton.IsChecked == true) _boot?.Overlay.SetArrangeMode(false);
        if (_boot is not null) _boot.Secrets.Changed -= ShowSecrets;
        base.OnClosed(e);
    }

    private void OnGameLogChanged(object? sender, TextChangedEventArgs e) => ShowGameLog();

    private void OnDetectGameLog(object? sender, RoutedEventArgs e)
    {
        GameLogBox.Text = "";
        ShowGameLog();
    }

    private void ShowGameLog() => ShowGameLogAsync().Forget("Settings: find Game.log");

    /// <summary>Not on the UI thread: a drive that has to wake up, or is on the network, takes seconds to answer.</summary>
    private async Task ShowGameLogAsync()
    {
        var search = ++_gameLogSearch;
        var choice = GameLogBox.Text;
        var line = await Task.Run(() => GameLogChoice.Describe(choice));
        if (search == _gameLogSearch) GameLogLine.Text = line;
    }

    private async void OnChooseGameFolder(object? sender, RoutedEventArgs e)
    {
        try
        {
            var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Star Citizen's folder (LIVE or StarCitizen)", AllowMultiple = false });
            if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path) GameLogBox.Text = path;
        }
        catch (Exception ex)
        {
            Failures.Report("Settings: choose the game folder", ex);
            GameLogLine.Text = "The folder dialog did not open. Type or paste the path instead.";
        }
    }

    private void ShowKeybindBackupStatus()
    {
        if (_boot is null) return;
        var monitor = _boot.KeybindBackup;
        if (monitor.LastRun is not { } when || monitor.LastFolder is null)
        {
            KeybindBackupStatus.Text = OneDrivePaths.BackupFolder(KeybindBackupFolderBox.Text, OrbitOSApp.Identity) is null
                ? "No OneDrive folder was found on this PC. Choose a folder to back up to."
                : "";
            return;
        }
        var lines = monitor.LastResults.Select(r => r.Outcome switch
        {
            KeybindBackupOutcome.NothingFound => $"{r.Game}: no keybind files found.",
            KeybindBackupOutcome.Unchanged => $"{r.Game}: up to date ({r.FileCount} files).",
            KeybindBackupOutcome.Saved => $"{r.Game}: saved {r.FileCount} files to {System.IO.Path.GetFileName(r.SnapshotFolder)}.",
            _ => $"{r.Game}: failed ({r.Error}).",
        });
        KeybindBackupStatus.Text = $"Last checked {when:t}. " + string.Join(" ", lines);
    }

    private async void OnBackUpKeybindsNow(object? sender, RoutedEventArgs e)
    {
        if (_boot is null) return;
        KeybindBackupStatus.Text = "Backing up…";
        try
        {
            // To what is typed now, so the button works before Save; Save then keeps it.
            await _boot.KeybindBackup.RunToAsync(KeybindBackupFolderBox.Text);
        }
        catch (Exception ex)
        {
            Failures.Report("Keybind backup", ex);
            KeybindBackupStatus.Text = $"Backup failed: {ex.Message}";
            return;
        }
        ShowKeybindBackupStatus();
    }

    private async void OnBrowseKeybindBackupFolder(object? sender, RoutedEventArgs e)
    {
        var folders = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Back keybinds up to",
            AllowMultiple = false,
        });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            KeybindBackupFolderBox.Text = path;
    }

    private async void OnResetAllTabs(object? sender, RoutedEventArgs e)
    {
        if (_main is null) return;
        if (await Dialogs.ConfirmAsync(this, WorkspaceStrings.ConfirmResetAll)) _main.StarCitizen.ResetAllTabs();
    }

    private async void OnCheckNow(object? sender, RoutedEventArgs e)
    {
        try
        {
            CheckNowButton.IsEnabled = false;
            UpdateLine.Text = "Checking for updates...";
            var res = await AutoUpdateService.CheckForUpdatesAsync();
            Trace.TraceInformation($"Settings: update check result Found={res.Found}, Message={res.Message}, Verified={res.Verified}");
            UpdateLine.Text = res.Message;
        }
        catch (Exception ex)
        {
            UpdateLine.Text = $"Check failed: {ex.Message}";
            Failures.Report("Update: check", ex);
        }
        finally
        {
            CheckNowButton.IsEnabled = true;
        }
    }

    /// <summary>Which replay is on, and a button for each that can be turned on while none is.</summary>
    private void ShowReplayStatus(string? problem = null)
    {
        if (_boot is null) return;
        ReplayStatus.Text = problem ?? _boot.Replay.Status;
        ReplayNvidiaButton.IsVisible = _boot.Replay.CanTurnOnNvidia;
        ReplayGameBarButton.IsVisible = _boot.Replay.CanTurnOnGameBar;
    }

    private async void OnTurnOnNvidiaReplay(object? sender, RoutedEventArgs e)
    {
        if (_boot is null) return;
        ReplayNvidiaButton.IsEnabled = false;
        try
        {
            var replay = _boot.Replay;
            ShowReplayStatus(await Task.Run(replay.TurnOnNvidiaAsync) ? null : StarCitizenStrings.ReplayNvidiaNotTurnedOn);
        }
        catch (Exception ex)
        {
            Failures.Report("Replay: turn on NVIDIA's", ex);
            ShowReplayStatus(StarCitizenStrings.ReplayNvidiaNotTurnedOn);
        }
        finally
        {
            ReplayNvidiaButton.IsEnabled = true;
        }
    }

    private void OnTurnOnGameBarReplay(object? sender, RoutedEventArgs e)
    {
        if (_boot is null) return;
        try
        {
            ShowReplayStatus(_boot.Replay.TurnOnGameBar() ? StarCitizenStrings.ReplayGameBarTurnedOn : StarCitizenStrings.ReplayGameBarNotTurnedOn);
        }
        catch (Exception ex)
        {
            Failures.Report("Replay: turn on the Game Bar's", ex);
            ShowReplayStatus(StarCitizenStrings.ReplayGameBarNotTurnedOn);
        }
    }

    private void OnOpenCaptureSettings(object? sender, RoutedEventArgs e)
        => SystemShell.Open("ms-settings:gaming-gamedvr", "Windows' capture settings");

    private void OnOpenPrivacyPolicy(object? sender, RoutedEventArgs e) => AppWindows.OpenPrivacyPolicy(OrbitOSApp.Identity);

    private void OnSendFeedback(object? sender, RoutedEventArgs e) => FeedbackPrompt.Create().ShowDialog(this);

    private void OnOpenLogs(object? sender, RoutedEventArgs e) => AppLog.OpenFolder(OrbitOSApp.Identity);
}
