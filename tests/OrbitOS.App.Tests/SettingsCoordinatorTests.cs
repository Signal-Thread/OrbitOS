using System.Reflection;
using System.Text.Json;
using Nexus.Core.Secrets;
using Nexus.Core.Voice;
using Nexus.UI.Telemetry;
using OrbitOS.App.Settings;

namespace OrbitOS.App.Tests;

/// <summary>
/// Saving the Settings dialog: one write, all or nothing, except that what the player turns off stays off even when
/// the file cannot be written.
/// </summary>
public class SettingsCoordinatorTests
{
    /// <summary>A stand-in for the settings file and for everything that runs on the settings.</summary>
    private sealed class Harness : ISettingsEffects
    {
        public OrbitOSSettings Live { get; }
        public bool DiskWorks { get; set; } = true;
        public List<string> Written { get; } = [];
        public List<string> Log { get; } = [];
        public List<UsageStats.Metric> Sent { get; } = [];
        public Action? OnWrite { get; set; }
        private readonly SettingsCoordinator _coordinator;

        public Harness(OrbitOSSettings? live = null)
        {
            Live = live ?? new OrbitOSSettings();
            _coordinator = new SettingsCoordinator(Live, TrySave, this, new UsageStats(() => Live.UsageStatsEnabled == true, Sent.Add));
        }

        public bool Save(Func<SettingsDraft, SettingsDraft> edit, bool countToggles = true)
            => _coordinator.TryApply(edit, countToggles);

        public Task<SettingsApplied> Save(SettingsDraft draft, Func<SettingsDraft, Task<SecretOutcome>> storeSecrets, SecretEdits? edits = null)
            => _coordinator.TryApplyAsync(draft, true, storeSecrets, edits);

        private bool TrySave(OrbitOSSettings settings)
        {
            Log.Add("write");
            OnWrite?.Invoke();
            if (DiskWorks) Written.Add(JsonSerializer.Serialize(settings));
            return DiskWorks;
        }

        public void ReportingChanged() => Log.Add("reporting");
        public void GameSourceChanged() => Log.Add("game");
        public void DiscordChanged() => Log.Add("discord");
        public void VoiceChanged() => Log.Add("voice");
        public void OverlayChanged() => Log.Add("overlay");
        public void ReplaysTurnedOff() => Log.Add("replay");
        public void KeybindBackupChanged() => Log.Add("keybinds");
        public void OptedOut() => Log.Add("opted out");
    }

    /// <summary>Every switch on, as far as it lets OrbitOS do something.</summary>
    private static OrbitOSSettings AllOn()
    {
        var s = new OrbitOSSettings();
        AllOnDraft.ApplyTo(s);
        return s;
    }

    private static readonly SettingsDraft AllOnDraft = new()
    {
        CrashReportingEnabled = true, UsageStatsEnabled = true, UseCommunityData = true, CommunityDataPrompted = true,
        ReadPassphraseFromGame = true, TelemetryPassphrase = "test-passphrase", GameLogPath = "test-game", TelemetryPort = 4000, ShieldAdvice = true, GameActionsEnabled = true,
        SaveReplayOnDeath = true, SaveReplayOnShipKill = true, SaveReplayOnCrimeStat = true, WatchFabricatorScreen = true,
        ReadReputationScreen = true, ReadScannerSignature = true, ReadRefineryScreen = true, ReadContractScreen = true, ReadSalvageDepot = true,
        SpeakAlerts = true, TabFollowOff = ["ship"], TabFollowDelaySeconds = 7,
        UexEnabled = true, UexTestMode = false, UexAppToken = "test-token", UexSecretKey = "test-key",
        DiscordEnabled = true, DiscordLocationDetail = DiscordLocationDetail.ExactPlace, DiscordShowHandle = true,
        OverlayEnabled = true, OverlayOnlyWhenGameFocused = true, OverlayAlwaysVisible = true, OverlayShowSeconds = 20,
        OverlayBackgroundOpacity = 0.8, OverlayShowsNetwork = true,
        VoiceEnabled = true, VoiceEngine = VoiceEngine.Phonon, VoiceName = "Test voice", PhononVoice = "Test Phonon", VoiceVolume = 40,
        KeybindBackupEnabled = true, KeybindBackupFolder = "test-folder", AutoDownloadUpdates = true,
    };

    /// <summary>Each thing the player can take back, by the property that does it.</summary>
    private static readonly Dictionary<string, Func<SettingsDraft, SettingsDraft>> OptOuts = new()
    {
        [nameof(SettingsDraft.CrashReportingEnabled)] = d => d with { CrashReportingEnabled = false },
        [nameof(SettingsDraft.UsageStatsEnabled)] = d => d with { UsageStatsEnabled = false },
        [nameof(SettingsDraft.UseCommunityData)] = d => d with { UseCommunityData = false },
        [nameof(SettingsDraft.GameActionsEnabled)] = d => d with { GameActionsEnabled = false },
        [nameof(SettingsDraft.SaveReplayOnDeath)] = d => d with { SaveReplayOnDeath = false },
        [nameof(SettingsDraft.SaveReplayOnShipKill)] = d => d with { SaveReplayOnShipKill = false },
        [nameof(SettingsDraft.SaveReplayOnCrimeStat)] = d => d with { SaveReplayOnCrimeStat = false },
        [nameof(SettingsDraft.WatchFabricatorScreen)] = d => d with { WatchFabricatorScreen = false },
        [nameof(SettingsDraft.ReadReputationScreen)] = d => d with { ReadReputationScreen = false },
        [nameof(SettingsDraft.ReadScannerSignature)] = d => d with { ReadScannerSignature = false },
        [nameof(SettingsDraft.ReadRefineryScreen)] = d => d with { ReadRefineryScreen = false },
        [nameof(SettingsDraft.ReadContractScreen)] = d => d with { ReadContractScreen = false },
        [nameof(SettingsDraft.ReadSalvageDepot)] = d => d with { ReadSalvageDepot = false },
        [nameof(SettingsDraft.SpeakAlerts)] = d => d with { SpeakAlerts = false },
        [nameof(SettingsDraft.UexEnabled)] = d => d with { UexEnabled = false },
        [nameof(SettingsDraft.UexTestMode)] = d => d with { UexTestMode = true },
        [nameof(SettingsDraft.UexAppToken)] = d => d with { UexAppToken = " " },
        [nameof(SettingsDraft.UexSecretKey)] = d => d with { UexSecretKey = "" },
        [nameof(SettingsDraft.DiscordEnabled)] = d => d with { DiscordEnabled = false },
        [nameof(SettingsDraft.DiscordLocationDetail)] = d => d with { DiscordLocationDetail = DiscordLocationDetail.StarSystem },
        [nameof(SettingsDraft.DiscordShowHandle)] = d => d with { DiscordShowHandle = false },
        [nameof(SettingsDraft.VoiceEnabled)] = d => d with { VoiceEnabled = false },
        [nameof(SettingsDraft.KeybindBackupEnabled)] = d => d with { KeybindBackupEnabled = false },
        [nameof(SettingsDraft.AutoDownloadUpdates)] = d => d with { AutoDownloadUpdates = false },
    };

    public static TheoryData<string> OptOutNames => [.. OptOuts.Keys];

    [Theory]
    [MemberData(nameof(OptOutNames))]
    public async Task Opting_out_while_an_earlier_save_waits_for_the_keyring_works_at_once_and_stays(string name)
    {
        var h = new Harness(AllOn());
        var keyring = new TaskCompletionSource<SecretOutcome>();
        var first = h.Save(AllOnDraft with { TelemetryPassphrase = "other" }, _ => keyring.Task);
        var optOut = OptOuts[name](AllOnDraft with { TelemetryPassphrase = "other" });

        List<SettingsDraft> stored = [];
        var second = h.Save(optOut, d => { stored.Add(d); return Task.FromResult(SecretOutcome.Ok); });
        Assert.Equal(Json(optOut with { TelemetryPassphrase = AllOnDraft.TelemetryPassphrase }), Json(SettingsDraft.From(h.Live)));
        Assert.Empty(stored);

        keyring.SetResult(SecretOutcome.Ok);
        Assert.True((await first).Saved);
        Assert.True((await second).Saved);
        Assert.All(h.Written, w => Assert.Equal(h.Written[^1], w));   // the first save did not turn it on again
        Assert.Equal(Json(optOut), Json(SettingsDraft.From(h.Live)));
        Assert.Equal(Json(optOut), Json(Assert.Single(stored)));
    }

    [Fact]
    public async Task Of_several_saves_waiting_only_the_newest_is_stored()
    {
        var h = new Harness();
        var keyring = new TaskCompletionSource<SecretOutcome>();
        var none = new SettingsDraft();
        List<string?> stored = [];
        Task<SettingsApplied> Save(string? token, bool wait = false) => h.Save(none with { UexAppToken = token }, d =>
        {
            stored.Add(d.UexAppToken);
            return wait ? keyring.Task : Task.FromResult(SecretOutcome.Ok);
        }, new SecretEdits(false, UexAppToken: true, false));

        var saves = new[] { Save("first", wait: true), Save("second"), Save(null), Save(null) };
        keyring.SetResult(SecretOutcome.Ok);
        var results = await Task.WhenAll(saves);

        // The first was stored, so it has to be removed again, though the settings in use never held it.
        Assert.Equal(["first", null], stored);
        Assert.Equal([true, false, false, true], results.Select(r => r.Saved));
        Assert.Null(h.Live.UexTradeLog.AppToken);
    }

    [Fact]
    public async Task A_switch_on_the_dashboard_while_a_save_waits_keeps_that_save_and_itself()
    {
        var h = new Harness();
        var keyring = new TaskCompletionSource<SecretOutcome>();
        var save = h.Save(new SettingsDraft { UexEnabled = true, UexAppToken = "typed" }, _ => keyring.Task);

        Assert.True(h.Save(d => d with { SpeakAlerts = true }));
        keyring.SetResult(SecretOutcome.Ok);

        Assert.True((await save).Saved);
        Assert.True(h.Live.UexTradeLog.Enabled && h.Live.SpeakAlerts);
    }

    [Fact]
    public async Task A_save_that_leaves_an_empty_box_alone_keeps_the_key_an_earlier_one_is_storing()
    {
        var h = new Harness();
        var keyring = new TaskCompletionSource<SecretOutcome>();
        var first = h.Save(new SettingsDraft { UexAppToken = "typed" }, _ => keyring.Task);
        // Settings was closed and opened again: the box shows no key yet.
        var second = h.Save(new SettingsDraft { ShieldAdvice = true }, _ => Task.FromResult(SecretOutcome.Ok));
        keyring.SetResult(SecretOutcome.Ok);

        Assert.True((await first).Saved && (await second).Saved);
        Assert.Equal("typed", h.Live.UexTradeLog.AppToken);
        Assert.True(h.Live.ShieldAdvice);
    }

    [Fact]
    public async Task A_first_run_answer_given_while_a_save_waits_keeps_the_keys_of_that_save()
    {
        var h = new Harness();
        var keyring = new TaskCompletionSource<SecretOutcome>();
        var save = h.Save(new SettingsDraft { UexAppToken = "typed", UsageStatsEnabled = true }, _ => keyring.Task);

        Assert.True(h.Save(d => d with { UsageStatsEnabled = false }));
        keyring.SetResult(SecretOutcome.Ok);

        Assert.True((await save).Saved);
        Assert.Equal("typed", h.Live.UexTradeLog.AppToken);
        Assert.False(h.Live.UsageStatsEnabled);
    }

    /// <summary>What <paramref name="s"/> says, comparable.</summary>
    private static string Json(OrbitOSSettings s) => JsonSerializer.Serialize(s);

    private static string Json(SettingsDraft d) => JsonSerializer.Serialize(d);

    [Fact]
    public void Every_property_of_a_draft_goes_into_the_settings_and_back()
    {
        var plain = SettingsDraft.From(new OrbitOSSettings());
        // A property added later must be given a value above, or this could not notice it missing.
        foreach (var p in typeof(SettingsDraft).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (p.Name is nameof(SettingsDraft.ReadPassphraseFromGame) or nameof(SettingsDraft.SpeakAlerts)
                or nameof(SettingsDraft.OverlayOnlyWhenGameFocused)) continue; // on by default: below
            Assert.False(Equals(p.GetValue(plain), p.GetValue(AllOnDraft)), p.Name);
        }

        Assert.Equal(Json(AllOnDraft), Json(SettingsDraft.From(AllOn())));
        var off = AllOnDraft with { ReadPassphraseFromGame = false, SpeakAlerts = false, OverlayOnlyWhenGameFocused = false };
        var s = new OrbitOSSettings();
        off.ApplyTo(s);
        Assert.Equal(Json(off), Json(SettingsDraft.From(s)));
    }

    [Fact]
    public void A_draft_tidies_what_it_is_given()
    {
        var d = new SettingsDraft
        {
            TelemetryPassphrase = "  a b ", UexAppToken = "   ", UexSecretKey = "\tkey\n", KeybindBackupFolder = "",
            TabFollowOff = ["ship", "ship", "foot"], TabFollowDelaySeconds = 500, VoiceVolume = -3,
            OverlayShowSeconds = 1, OverlayBackgroundOpacity = 4,
        };

        Assert.Equal("a b", d.TelemetryPassphrase);
        Assert.Null(d.UexAppToken);
        Assert.Equal("key", d.UexSecretKey);
        Assert.Null(d.KeybindBackupFolder);
        Assert.Equal(["ship", "foot"], d.TabFollowOff);
        Assert.Equal(120, d.TabFollowDelaySeconds);
        Assert.Equal(0, d.VoiceVolume);
        Assert.Equal(3, d.OverlayShowSeconds);
        Assert.Equal(1, d.OverlayBackgroundOpacity);
    }

    [Fact]
    public void The_text_of_a_draft_never_holds_a_secret()
    {
        var text = $"{AllOnDraft} {AllOnDraft with { UexEnabled = false }}";
        Assert.DoesNotContain("test-passphrase", text);
        Assert.DoesNotContain("test-token", text);
        Assert.DoesNotContain("test-key", text);
    }

    [Fact]
    public void An_unticked_consent_never_asked_for_stays_unanswered()
    {
        Assert.Null(SettingsDraft.Answer(saved: null, ticked: false));
        Assert.True(SettingsDraft.Answer(saved: null, ticked: true));
        Assert.False(SettingsDraft.Answer(saved: true, ticked: false));
        Assert.False(SettingsDraft.Answer(saved: false, ticked: false));
    }

    [Fact]
    public void A_save_writes_the_file_once_and_then_applies_everything_once()
    {
        var h = new Harness();

        Assert.True(h.Save(_ => AllOnDraft));

        Assert.Equal(["write", "reporting", "game", "discord", "voice", "overlay", "keybinds"], h.Log);
        Assert.Equal(Json(AllOnDraft), Json(SettingsDraft.From(h.Live)));
        Assert.Equal(Json(h.Live), Assert.Single(h.Written));
    }

    [Fact]
    public void Turning_everything_off_stops_it_before_the_write_and_only_once()
    {
        var h = new Harness(AllOn());
        h.OnWrite = () => Assert.Equal(Json(SettingsDraft.From(h.Live)), Json(Off(AllOnDraft)));

        Assert.True(h.Save(Off));

        Assert.Equal(["reporting", "discord", "voice", "replay", "opted out", "write"], h.Log);
        Assert.Equal(Json(h.Live), Assert.Single(h.Written));

        static SettingsDraft Off(SettingsDraft d) => OptOuts.Values.Aggregate(d, (draft, optOut) => optOut(draft));
    }

    [Fact]
    public void Saving_without_a_change_writes_once_and_disturbs_nothing()
    {
        var h = new Harness(AllOn());
        Assert.True(h.Save(d => d));
        Assert.Equal(["write"], h.Log);
        Assert.Empty(h.Sent);
    }

    [Fact]
    public void A_consent_is_not_in_effect_while_it_is_being_written()
    {
        var h = new Harness();
        h.OnWrite = () => Assert.Equal(Json(new OrbitOSSettings()), Json(h.Live));
        Assert.True(h.Save(_ => AllOnDraft));
        Assert.True(h.Live.UseCommunityData);
    }

    [Fact]
    public void When_the_write_fails_nothing_new_is_in_effect()
    {
        var h = new Harness { DiskWorks = false };
        var before = Json(h.Live);

        Assert.False(h.Save(_ => AllOnDraft));

        Assert.Equal(before, Json(h.Live));
        Assert.Equal(["write"], h.Log);
        Assert.Empty(h.Sent);
    }

    [Theory]
    [MemberData(nameof(OptOutNames))]
    public void When_the_write_fails_each_opt_out_still_holds(string property)
    {
        var h = new Harness(AllOn()) { DiskWorks = false };
        var optOut = OptOuts[property];

        // Together with changes that must go back.
        Assert.False(h.Save(d => optOut(d) with { ShieldAdvice = false, OverlayShowSeconds = 30, TelemetryPassphrase = "other", VoiceVolume = 90 }));

        Assert.NotEqual(Json(AllOnDraft), Json(SettingsDraft.From(h.Live)));
        Assert.Equal(Json(optOut(AllOnDraft)), Json(SettingsDraft.From(h.Live)));
        Assert.Contains("opted out", h.Log);
        Assert.True(h.Log.IndexOf("opted out") < h.Log.IndexOf("write"));
    }

    /// <summary>Lowering the detail takes something back; raising it, or turning Discord on with it, waits for the file.</summary>
    [Theory]
    [InlineData(DiscordLocationDetail.ExactPlace, DiscordLocationDetail.Planet, DiscordLocationDetail.Planet)]
    [InlineData(DiscordLocationDetail.Planet, DiscordLocationDetail.StarSystem, DiscordLocationDetail.StarSystem)]
    [InlineData(DiscordLocationDetail.StarSystem, DiscordLocationDetail.Off, DiscordLocationDetail.Off)]
    [InlineData(DiscordLocationDetail.StarSystem, DiscordLocationDetail.ExactPlace, DiscordLocationDetail.StarSystem)]
    public void When_the_write_fails_only_a_lower_location_detail_holds(DiscordLocationDetail before, DiscordLocationDetail wanted, DiscordLocationDetail held)
    {
        var live = AllOn();
        live.Discord.LocationDetail = before;
        var h = new Harness(live) { DiskWorks = false };

        Assert.False(h.Save(d => d with { DiscordLocationDetail = wanted }));

        Assert.Equal(held, h.Live.Discord.LocationDetail);
        Assert.Equal(held == before ? ["write"] : ["discord", "opted out", "write"], h.Log);
    }

    [Fact]
    public void A_changed_location_detail_is_passed_on_to_Discord_once()
    {
        var h = new Harness(AllOn());
        Assert.True(h.Save(d => d with { DiscordLocationDetail = DiscordLocationDetail.Planet }));
        Assert.Equal(["discord", "opted out", "write"], h.Log);
        h.Log.Clear();
        Assert.True(h.Save(d => d with { DiscordLocationDetail = DiscordLocationDetail.ExactPlace }));
        Assert.Equal(["write", "discord"], h.Log);
    }

    [Fact]
    public void Declining_what_was_never_asked_holds_when_the_write_fails()
    {
        var h = new Harness { DiskWorks = false };
        Assert.False(h.Save(d => d with { CrashReportingEnabled = false }, countToggles: false));
        Assert.False(h.Live.CrashReportingEnabled);
        Assert.Null(h.Live.UsageStatsEnabled);
    }

    [Fact]
    public void Trying_again_once_the_disk_works_saves_it_all()
    {
        var h = new Harness(AllOn()) { DiskWorks = false };
        SettingsDraft Edit(SettingsDraft d) => AllOnDraft with { DiscordEnabled = false, UexAppToken = "new-token", OverlayShowSeconds = 30 };
        Assert.False(h.Save(Edit));
        Assert.Equal("test-token", h.Live.UexTradeLog.AppToken);
        h.Log.Clear();

        h.DiskWorks = true;
        Assert.True(h.Save(Edit));

        Assert.Equal(["write", "overlay"], h.Log); // Discord was already off
        Assert.Equal("new-token", h.Live.UexTradeLog.AppToken);
        Assert.Equal(Json(h.Live), Assert.Single(h.Written));
    }

    [Fact]
    public void Settings_the_dialog_does_not_edit_are_written_as_they_are()
    {
        var live = new OrbitOSSettings { InstallId = "install-1", GameLogPath = "a.log", ActionPad = ["lights"], OfferedDefaultTabs = ["overview"] };
        live.Overlay.X = 12;
        live.Voice.DisabledCallouts.Add("ScHull");
        live.WantedBlueprints.Add(new WantedBlueprint { Name = "Test item" });
        live.Dashboard.ActiveWorkspaceId = "mine";
        var expected = Json(live);
        var h = new Harness(live);

        Assert.True(h.Save(d => d));

        Assert.Equal(expected, Assert.Single(h.Written));
        Assert.Equal(expected, Json(h.Live));
    }

    [Fact]
    public void Opting_out_of_usage_statistics_sends_nothing_about_that_save()
    {
        var h = new Harness(AllOn());
        Assert.True(h.Save(d => d with { UsageStatsEnabled = false, DiscordEnabled = false }));
        Assert.Empty(h.Sent);
    }

    [Fact]
    public void Opting_in_to_usage_statistics_sends_the_states_and_what_changed_with_it()
    {
        var h = new Harness();
        Assert.True(h.Save(d => d with { UsageStatsEnabled = true, CrashReportingEnabled = true, ShieldAdvice = true }));

        Assert.Equal([UsageStats.AppLaunch, UsageStats.FeatureToggled], h.Sent.Select(m => m.Name));
        Assert.Equal(false, h.Sent[0].Attributes.Single(a => a.Key == "feature.shield_advice").Value);
        Assert.Equal("shield_advice", h.Sent[1].Attributes.Single(a => a.Key == "feature").Value);
    }

    [Fact]
    public void Another_Game_log_or_port_connects_again_once_and_only_when_it_was_saved()
    {
        var h = new Harness { DiskWorks = false };
        Assert.False(h.Save(d => d with { GameLogPath = "elsewhere" }));
        Assert.DoesNotContain("game", h.Log);
        h.DiskWorks = true;
        Assert.True(h.Save(d => d with { GameLogPath = " elsewhere ", TelemetryPort = 70000 }));
        Assert.Single(h.Log, "game");
        Assert.Equal(("elsewhere", 65535), (h.Live.GameLogPath, h.Live.TelemetryPort));
        Assert.True(h.Save(d => d with { ShieldAdvice = true }));
        Assert.Single(h.Log, "game");
    }

    [Fact]
    public void A_first_run_prompt_counts_no_toggle()
    {
        var h = new Harness(new OrbitOSSettings { UsageStatsEnabled = true });
        Assert.True(h.Save(d => d with { UseCommunityData = true, CommunityDataPrompted = true }, countToggles: false));
        Assert.Empty(h.Sent);
    }

    [Fact]
    public void With_the_real_file_a_failed_save_keeps_the_file_and_a_retry_replaces_it()
    {
        var dir = Directory.CreateTempSubdirectory("orbitos-settings-");
        try
        {
            var folder = Path.Combine(dir.FullName, "data");
            var store = new OrbitOSSettingsStore(Path.Combine(folder, "settings.json"));
            var live = store.Load();
            AllOnDraft.ApplyTo(live);
            Assert.True(store.TrySave(live));
            var h = new Harness(live);
            var coordinator = new SettingsCoordinator(live, store.TrySave, h, new UsageStats(() => false));
            var wanted = AllOnDraft with { UseCommunityData = false, ShieldAdvice = false };

            // A file where the folder should be: unwritable for everyone, root included.
            var aside = folder + ".aside";
            Directory.Move(folder, aside);
            File.WriteAllText(folder, "");
            Assert.False(coordinator.TryApply(_ => wanted, countToggles: true));
            Assert.False(live.UseCommunityData);
            Assert.True(live.ShieldAdvice);

            File.Delete(folder);
            Directory.Move(aside, folder);
            var onDisk = new OrbitOSSettingsStore(store.Path).Load();
            Assert.True(onDisk.UseCommunityData);
            Assert.True(onDisk.ShieldAdvice);

            Assert.True(coordinator.TryApply(_ => wanted, countToggles: true));
            Assert.Equal(Json(live), Json(new OrbitOSSettingsStore(store.Path).Load()));
            Assert.Equal(Json(wanted), Json(SettingsDraft.From(live)));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
