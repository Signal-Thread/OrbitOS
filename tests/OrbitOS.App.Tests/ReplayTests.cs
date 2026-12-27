using System.Runtime.InteropServices;
using Nexus.Core.Telemetry;
using OrbitOS.App.Resources;
using OrbitOS.App.Services.Replay;
using OrbitOS.App.Settings;
using OrbitOS.App.Telemetry;
using OrbitOS.App.ViewModels;
using Sc.Game.Telemetry.V1;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;
using EventType = Sc.Game.Telemetry.V1.GameEvent.Types.GameEventType;

namespace OrbitOS.App.Tests;

/// <summary>Saving an instant replay when the player is downed or killed.</summary>
public sealed class ReplayTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 27, 3, 11, 37, TimeSpan.Zero);

    private sealed class Harness : IDisposable
    {
        private readonly ScTelemetryState _state = new();
        private ulong _sequence;

        public Harness(bool enabled = true, bool sample = false)
        {
            Settings = new OrbitOSSettings { SaveReplayOnDeath = enabled };
            Vm = new StarCitizenViewModel(() => Settings, () => sample)
            {
                Clock = () => Now,
                SaveReplay = () => { Saved++; return Result; },
            };
            if (sample) Vm.Start();
            else Frame(); // the first frame only sets where counting starts
        }

        public OrbitOSSettings Settings { get; }
        public StarCitizenViewModel Vm { get; }
        public DateTimeOffset Now { get; private set; } = T0;
        public int Saved { get; private set; }
        /// <summary>What a save comes to: whether a clip was written.</summary>
        public Task<bool> Result { get; set; } = Task.FromResult(true);

        public void After(double seconds) => Now = Now.AddSeconds(seconds);

        public void Frame(float health = 0, params EventType[] events)
        {
            var frame = new TelemetryStreamResponse
            {
                Header = new FrameHeader { Sequence = ++_sequence, GameTimeUnixMs = Now.ToUnixTimeMilliseconds() },
                Actor = new ActorFrame { Vitals = new ActorVitals { Health = new Gauge { Current = health, Max = 100 } } },
                Events = new EventsFrame(),
            };
            foreach (var e in events) frame.Events.Events.Add(new GameEvent { Type = e });
            Vm.ShowLiveSnapshot(_state.Apply(frame, Now));
        }

        /// <summary>A frame with the CrimeStat, and the jurisdiction it holds in (null: the game does not say).</summary>
        public void Rating(uint crimeStat, string? jurisdiction = "hurston")
        {
            var state = new ActorState { CrimeStat = crimeStat };
            if (jurisdiction is not null)
                state.Location = new ActorLocation { Jurisdiction = new LocationName { Id = jurisdiction, DisplayName = jurisdiction } };
            Vm.ShowLiveSnapshot(_state.Apply(new TelemetryStreamResponse
            {
                Header = new FrameHeader { Sequence = ++_sequence, GameTimeUnixMs = Now.ToUnixTimeMilliseconds() },
                Actor = new ActorFrame { State = state },
            }, Now));
        }

        public void Dispose() => Vm.Dispose();
    }

    [Fact]
    public void Off_by_default_and_reported_as_a_feature_state()
    {
        Assert.False(new OrbitOSSettings().SaveReplayOnDeath);
        Assert.True(FeatureStates.Capture(new OrbitOSSettings { SaveReplayOnDeath = true })["replay_on_death"]);
        Assert.False(new OrbitOSSettings().SaveReplayOnCrimeStat);
        Assert.True(FeatureStates.Capture(new OrbitOSSettings { SaveReplayOnCrimeStat = true })["replay_on_crimestat"]);
        Assert.False(new OrbitOSSettings().SaveReplayOnShipKill);
        Assert.True(FeatureStates.Capture(new OrbitOSSettings { SaveReplayOnShipKill = true })["replay_on_ship_kill"]);

        using var h = new Harness(enabled: false);
        h.Frame(0, EventType.ActorDead);
        Assert.Equal(0, h.Saved);
    }

    [Fact]
    public void Being_killed_outright_saves_one_replay_each_time()
    {
        using var h = new Harness();
        h.Frame(0, EventType.ActorDead);
        Assert.Equal(1, h.Saved);
        h.After(60);
        h.Frame(100, EventType.ActorRespawn);
        h.After(60);
        h.Frame(0, EventType.ActorDead);
        Assert.Equal(2, h.Saved);
    }

    [Fact]
    public void Bleeding_out_after_being_downed_saves_nothing_more()
    {
        using var h = new Harness();
        h.Frame(100, EventType.ActorDowned); // the health reading can still be the one from before
        h.After(1);
        h.Frame(100);
        h.After(200);
        h.Frame(0, EventType.ActorDead);
        Assert.Equal(1, h.Saved);
    }

    [Fact]
    public void A_death_after_being_revived_is_a_new_one()
    {
        using var h = new Harness();
        h.Frame(0, EventType.ActorDowned);
        h.After(60);
        h.Frame(90);
        h.After(60);
        h.Frame(0, EventType.ActorDead);
        Assert.Equal(2, h.Saved);
    }

    [Fact]
    public void Telemetry_and_the_log_reporting_one_death_save_one_replay()
    {
        using var h = new Harness();
        h.Vm.ApplyLogEvent(new PlayerDied(h.Now, "Pilot", null));
        h.After(1);
        h.Vm.ApplyLogEvent(new HudNotification(h.Now, "Incapacitated: While incapacitated, ask others in your party", null));
        h.Frame(0, EventType.ActorDowned);
        Assert.Equal(1, h.Saved);
        h.After(120);
        h.Frame(0, EventType.ActorDead);
        Assert.Equal(1, h.Saved);
    }

    private static VehicleDestroyed Destroyed(DateTimeOffset at, string ship = "11", string? owner = "200", string? killer = "Pilot", string? killerId = "100") =>
        new(at, ship, owner, killer, killerId);

    private static Harness ShipKills(bool deaths = false)
    {
        var h = new Harness(enabled: deaths);
        h.Settings.SaveReplayOnShipKill = true;
        h.Vm.ApplyLogEvent(new PlayerLoggedIn(h.Now, "Pilot"));
        return h;
    }

    [Fact]
    public void Destroying_another_players_ship_saves_a_replay()
    {
        using var h = ShipKills();
        h.Vm.ApplyLogEvent(Destroyed(h.Now));
        Assert.Equal(1, h.Saved);

        h.After(1);
        h.Vm.ApplyLogEvent(Destroyed(h.Now, ship: "12")); // in the clip about to be saved
        Assert.Equal(1, h.Saved);

        h.After(10);
        h.Vm.ApplyLogEvent(Destroyed(h.Now, ship: "12")); // the same ship again
        Assert.Equal(1, h.Saved);
        h.Vm.ApplyLogEvent(Destroyed(h.Now, ship: "13"));
        Assert.Equal(2, h.Saved);

        h.After(10);
        h.Frame(0, EventType.ActorDead); // deaths are the other option
        Assert.Equal(2, h.Saved);
    }

    [Fact]
    public void Only_your_kills_of_other_players_ships_count()
    {
        using var h = ShipKills();
        h.Vm.ApplyLogEvent(Destroyed(h.Now, ship: "1", owner: null)); // an NPC's
        h.Vm.ApplyLogEvent(Destroyed(h.Now, ship: "2", owner: "100")); // your own
        h.Vm.ApplyLogEvent(Destroyed(h.Now, ship: "3", killer: "Someone_Else", killerId: "300"));
        h.Vm.ApplyLogEvent(Destroyed(h.Now, ship: "4", killer: null, killerId: null));
        h.Vm.ApplyLogEvent(Destroyed(h.Now.AddMinutes(-5), ship: "5"));
        Assert.Equal(0, h.Saved);

        h.Settings.SaveReplayOnShipKill = false;
        h.Vm.ApplyLogEvent(Destroyed(h.Now, ship: "6"));
        Assert.Equal(0, h.Saved);

        using var unknown = new Harness();
        unknown.Settings.SaveReplayOnShipKill = true;
        unknown.Vm.ApplyLogEvent(Destroyed(unknown.Now)); // no login line: whose kill it is, is unknown
        Assert.Equal(0, unknown.Saved);
    }

    [Fact]
    public void Dying_in_the_same_blast_shares_the_clip_and_dying_later_does_not()
    {
        using var together = ShipKills(deaths: true);
        together.Vm.ApplyLogEvent(Destroyed(together.Now));
        together.After(1);
        together.Frame(0, EventType.ActorDead);
        Assert.Equal(1, together.Saved);

        using var later = ShipKills(deaths: true);
        later.Vm.ApplyLogEvent(Destroyed(later.Now));
        later.After(10);
        later.Frame(0, EventType.ActorDead);
        Assert.Equal(2, later.Saved);
    }

    private static Harness CrimeStats()
    {
        var h = ShipKills();
        h.Settings.SaveReplayOnCrimeStat = true;
        return h;
    }

    [Fact]
    public void A_rising_CrimeStat_saves_one_replay_from_either_source()
    {
        using var h = CrimeStats();
        h.Rating(0);
        h.After(1);
        h.Rating(2);
        Assert.Equal(1, h.Saved);
        h.After(4);
        h.Vm.ApplyLogEvent(new CrimeStatChanged(h.Now, +1)); // the log's notice for the same crime
        Assert.Equal(1, h.Saved);

        h.After(60);
        h.Vm.ApplyLogEvent(new CrimeStatChanged(h.Now, +1));
        Assert.Equal(2, h.Saved);

        h.After(60);
        h.Vm.ApplyLogEvent(new CrimeStatChanged(h.Now, -1));
        h.Vm.ApplyLogEvent(new CrimeStatChanged(h.Now, 0));
        Assert.Equal(2, h.Saved);

        h.Settings.SaveReplayOnCrimeStat = false;
        h.Vm.ApplyLogEvent(new CrimeStatChanged(h.Now, +1));
        Assert.Equal(2, h.Saved);
    }

    [Fact]
    public void A_CrimeStat_you_already_had_saves_nothing()
    {
        using var h = CrimeStats();
        h.Rating(2); // the first reading
        h.After(1);
        h.Rating(3, "crusader"); // another jurisdiction, with its own rating
        h.After(1);
        h.Rating(0, null); // loading
        h.After(1);
        h.Rating(3, "crusader");
        h.After(1);
        h.Rating(1, "crusader");
        Assert.Equal(0, h.Saved);

        // As in a real log: respawning in a jurisdiction announces the rating held there.
        h.Vm.ApplyLogEvent(new JurisdictionEntered(h.Now, "Crusader Industries"));
        h.Vm.ApplyLogEvent(new CrimeStatChanged(h.Now, +1));
        Assert.Equal(0, h.Saved);
        h.After(30);
        h.Vm.ApplyLogEvent(new CrimeStatChanged(h.Now, +1));
        Assert.Equal(1, h.Saved);
    }

    [Fact]
    public async Task A_save_that_failed_does_not_hold_back_the_next_one()
    {
        using var h = CrimeStats();
        var first = new TaskCompletionSource<bool>();
        h.Result = first.Task;
        h.Vm.ApplyLogEvent(Destroyed(h.Now));
        h.After(4);
        h.Vm.ApplyLogEvent(new CrimeStatChanged(h.Now, +1)); // still being saved: the clip will show this too
        Assert.Equal(1, h.Saved);

        first.SetResult(false); // the game was not in front
        await h.Vm.LastReplay;
        h.Result = Task.FromResult(true);
        h.After(1);
        h.Vm.ApplyLogEvent(new CrimeStatChanged(h.Now, +1));
        Assert.Equal(2, h.Saved);
    }

    [Fact]
    public async Task A_late_failure_does_not_undo_a_newer_save()
    {
        using var h = CrimeStats();
        var first = new TaskCompletionSource<bool>();
        h.Result = first.Task;
        h.Vm.ApplyLogEvent(Destroyed(h.Now));
        var failing = h.Vm.LastReplay;
        h.After(20);
        h.Result = Task.FromResult(true);
        h.Vm.ApplyLogEvent(Destroyed(h.Now, ship: "12"));
        first.SetResult(false);
        await failing;

        h.After(5);
        h.Vm.ApplyLogEvent(new CrimeStatChanged(h.Now, +1));
        Assert.Equal(2, h.Saved);
    }

    [Fact]
    public void A_new_game_session_forgets_the_ships_of_the_last_one()
    {
        using var h = ShipKills();
        h.Vm.ApplyLogEvent(Destroyed(h.Now));
        h.After(60);
        h.Vm.ApplyLogEvent(new LogStarted(h.Now));
        h.Vm.ApplyLogEvent(new PlayerLoggedIn(h.Now, "Pilot"));
        h.Vm.ApplyLogEvent(Destroyed(h.Now));
        Assert.Equal(2, h.Saved);
    }

    [Fact]
    public void The_CrimeStat_for_a_kill_shares_its_clip()
    {
        using var h = CrimeStats();
        h.Vm.ApplyLogEvent(Destroyed(h.Now));
        h.After(5);
        h.Vm.ApplyLogEvent(new CrimeStatChanged(h.Now, +1));
        Assert.Equal(1, h.Saved);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Both_sources_reporting_a_bleed_out_save_nothing_more(bool telemetryFirst)
    {
        using var h = new Harness();
        void FromLog() => h.Vm.ApplyLogEvent(new PlayerDied(h.Now, "Pilot", null));
        void FromTelemetry() => h.Frame(0, EventType.ActorDead);

        h.Frame(0, EventType.ActorDowned);
        h.After(200);
        if (telemetryFirst) FromTelemetry(); else FromLog();
        h.After(1);
        if (telemetryFirst) FromLog(); else FromTelemetry();
        Assert.Equal(1, h.Saved);

        h.After(60);
        h.Frame(100, EventType.ActorRespawn);
        h.After(60);
        h.Frame(0, EventType.ActorDead);
        Assert.Equal(2, h.Saved);
    }

    [Fact]
    public void Old_log_lines_other_players_and_sample_data_save_nothing()
    {
        using var h = new Harness();
        h.Vm.ApplyLogEvent(new PlayerLoggedIn(h.Now, "Pilot"));
        h.Vm.ApplyLogEvent(new PlayerDied(h.Now.AddMinutes(-5), "Pilot", null));
        h.Vm.ApplyLogEvent(new PlayerDied(h.Now, "Someone_Else", null));
        Assert.Equal(0, h.Saved);
        h.Vm.ApplyLogEvent(new PlayerDied(h.Now, "Pilot", null));
        Assert.Equal(1, h.Saved);

        using var sample = new Harness(sample: true);
        sample.Frame(0);
        sample.Frame(0, EventType.ActorDead);
        Assert.Equal(0, sample.Saved);
    }

    // --- saving

    /// <summary>A clock that jumps straight to the end of every delay.</summary>
    private sealed class SkippingClock : TimeProvider
    {
        private DateTimeOffset _now = T0;
        public override DateTimeOffset GetUtcNow() => _now;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            if (dueTime > TimeSpan.Zero) _now += dueTime;
            return System.CreateTimer(callback, state, dueTime == Timeout.InfiniteTimeSpan ? dueTime : TimeSpan.Zero, period);
        }
    }

    private const int Shift = 0x10, Alt = 0x12, F10 = 121, G = 0x47, Win = 0x5B;

    /// <summary>A PC with the registry values read from a real one (NVIDIA App 11.0.9, Windows 11 26H2).</summary>
    private sealed class FakePc : IReplayPc, IDisposable
    {
        private readonly DirectoryInfo _videos = Directory.CreateTempSubdirectory("orbitos-replay-");
        public Dictionary<string, int> Numbers { get; } = new()
        {
            ["GameDVR_Enabled"] = 1, ["AppCaptureEnabled"] = 1, ["HistoricalCaptureEnabled"] = 1,
            ["IsShadowPlayEnabled"] = 1, [NvidiaRecorder.ReplayFlag] = 1,
            ["DVRHKeyCount"] = 2, ["DVRHKey0"] = Alt, ["DVRHKey1"] = F10,
            ["IRToggleHKeyCount"] = 3, ["IRToggleHKey0"] = Alt, ["IRToggleHKey1"] = Shift, ["IRToggleHKey2"] = F10,
        };
        public string? OverlayJson { get; set; }
        public bool OverlayRunning { get; set; } = true;
        public bool InGame { get; init; } = true;
        public HashSet<int> Held { get; } = [];
        public int KeyChecks { get; private set; }
        public int LetGoAfterChecks { get; init; } = int.MaxValue;
        public bool Works { get; set; } = true;
        public List<int[]> Pressed { get; } = [];

        public bool NvidiaOn { set => Numbers[NvidiaRecorder.ReplayFlag] = value ? 1 : 0; }
        public bool XboxOn { get => Numbers["HistoricalCaptureEnabled"] == 1; set => Numbers["HistoricalCaptureEnabled"] = value ? 1 : 0; }

        public int? ReadNumber(string key, string name) => Numbers.TryGetValue(name, out var n) ? n : null;
        public string? ReadText(string key, string name) => name == "DefaultPathW" ? Path.Combine(_videos.FullName, "NVIDIA") : null;
        public void WriteNumber(string key, string name, int value) => Numbers[name] = value;
        public string? ReadLocalAppData(string relativePath) => OverlayJson;
        public bool IsRunning(string processName) => OverlayRunning && processName == "NVIDIA Overlay";
        public bool IsGameInFront() => InGame;
        public string CapturesFolder => Path.Combine(_videos.FullName, "Captures");

        public bool IsDown(int key)
        {
            if (Held.Contains(key) && ++KeyChecks > LetGoAfterChecks) Held.Clear();
            return Held.Contains(key);
        }

        public bool Press(IReadOnlyList<int> keys)
        {
            Pressed.Add([.. keys]);
            if (!Works) return true; // as Windows does for a game run as administrator
            if (keys.SequenceEqual([Alt, Shift, F10])) Numbers[NvidiaRecorder.ReplayFlag] ^= 1;
            if (keys.SequenceEqual([Alt, F10])) WriteClip(Path.Combine("NVIDIA", "Star Citizen"));
            if (keys.SequenceEqual([Win, Alt, G])) WriteClip("Captures");
            return true;
        }

        public void WriteClip(string folder, DateTimeOffset? at = null)
        {
            var file = Path.Combine(_videos.CreateSubdirectory(folder).FullName, "clip.mp4");
            File.WriteAllText(file, "");
            File.SetLastWriteTimeUtc(file, (at ?? T0.AddMinutes(1)).UtcDateTime);
        }

        public ReplaySaver Saver() => new(new InstantReplay(this), new SkippingClock());
        public void Dispose() => _videos.Delete(recursive: true);
    }

    private static string? Prompt => UserPrompts.Current.FirstOrDefault(p => p.Key == ReplaySaver.Area)?.Message;

    [Theory]
    [InlineData(true, true, "NVIDIA", new[] { Alt, F10 })]
    [InlineData(true, false, "NVIDIA", new[] { Alt, F10 })]
    [InlineData(false, true, "Xbox Game Bar", new[] { Win, Alt, G })]
    public async Task Whichever_replay_is_on_is_used(bool nvidia, bool xbox, string name, int[] keys)
    {
        using var pc = new FakePc { NvidiaOn = nvidia, XboxOn = xbox };
        var saver = pc.Saver();
        Assert.Contains(name, saver.Status);
        Assert.True(await saver.SaveAsync());
        Assert.Equal(keys, Assert.Single(pc.Pressed));
    }

    [Fact]
    public async Task Neither_is_turned_on_without_a_click()
    {
        using var pc = new FakePc { NvidiaOn = false, XboxOn = false };
        var saver = pc.Saver();
        Assert.Equal(StarCitizenStrings.ReplayStatusOff, saver.Status);
        Assert.True(saver.CanTurnOnNvidia && saver.CanTurnOnGameBar);
        Assert.False(await saver.SaveAsync());
        Assert.Empty(pc.Pressed);
        Assert.False(pc.XboxOn);
        UserPrompts.Clear(ReplaySaver.Area);
    }

    [Fact]
    public async Task The_Nvidia_button_presses_its_toggle_once_from_Settings()
    {
        using var pc = new FakePc { NvidiaOn = false, XboxOn = false, InGame = false };
        var saver = pc.Saver();
        Assert.True(await saver.TurnOnNvidiaAsync());
        Assert.True(await saver.TurnOnNvidiaAsync()); // on already: a second press would turn it off
        Assert.Equal([Alt, Shift, F10], Assert.Single(pc.Pressed));
        Assert.False(saver.CanTurnOnNvidia || saver.CanTurnOnGameBar);
        Assert.False(pc.XboxOn);

        using var deaf = new FakePc { NvidiaOn = false, XboxOn = false, Works = false };
        Assert.False(await deaf.Saver().TurnOnNvidiaAsync());
        Assert.False(deaf.XboxOn);
    }

    [Fact]
    public void The_Game_Bar_button_changes_the_Windows_settings()
    {
        using var pc = new FakePc { XboxOn = false, OverlayRunning = false };
        pc.Numbers.Remove("AppCaptureEnabled");
        var saver = pc.Saver();
        Assert.False(saver.CanTurnOnNvidia);
        Assert.True(saver.TurnOnGameBar());
        Assert.Contains("Xbox Game Bar", saver.Status);
        Assert.Empty(pc.Pressed);
    }

    [Theory]
    [InlineData(0, "{\"video\": {\"irEnabled\": true}}")]
    [InlineData(7, null)]
    public async Task The_toggle_is_never_pressed_when_the_state_is_uncertain(int flag, string? json)
    {
        using var pc = new FakePc { XboxOn = false, OverlayJson = json };
        pc.Numbers[NvidiaRecorder.ReplayFlag] = flag;
        var saver = pc.Saver();
        Assert.False(saver.CanTurnOnNvidia);
        Assert.False(await saver.TurnOnNvidiaAsync());
        Assert.Empty(pc.Pressed);
    }

    [Fact]
    public async Task The_player_is_told_when_no_clip_appears_until_one_does()
    {
        using var pc = new FakePc { Works = false };
        pc.WriteClip("NVIDIA", T0); // from before
        Assert.False(await pc.Saver().SaveAsync());
        Assert.Equal(StarCitizenStrings.ReplayNotSavedNvidia, Prompt);

        pc.NvidiaOn = pc.XboxOn = false;
        Assert.False(await pc.Saver().SaveAsync());
        Assert.Equal(StarCitizenStrings.ReplayNoneOn, Prompt);

        pc.NvidiaOn = pc.Works = true;
        Assert.True(await pc.Saver().SaveAsync());
        Assert.Null(Prompt);
    }

    [Fact]
    public async Task Other_held_keys_are_waited_for_but_not_for_ever()
    {
        using var letGo = new FakePc { Held = { Shift }, LetGoAfterChecks = 3 };
        Assert.True(await letGo.Saver().SaveAsync());

        using var held = new FakePc { Held = { Shift } };
        Assert.False(await held.Saver().SaveAsync());
        Assert.Empty(held.Pressed);
    }

    [Fact]
    public async Task Keys_of_the_shortcut_the_player_already_holds_are_left_alone()
    {
        using var pc = new FakePc { Held = { Alt } };
        await pc.Saver().SaveAsync();
        Assert.Equal([F10], Assert.Single(pc.Pressed));
    }

    [Fact]
    public async Task Nothing_is_pressed_while_another_window_is_in_front()
    {
        using var pc = new FakePc { InGame = false };
        Assert.False(await pc.Saver().SaveAsync());
        Assert.Empty(pc.Pressed);
    }

    [Fact]
    public async Task Without_Windows_there_is_nothing_to_do()
    {
        var saver = new ReplaySaver(new InstantReplay(null), new SkippingClock());
        Assert.False(saver.CanTurnOnNvidia || saver.CanTurnOnGameBar);
        Assert.False(await saver.SaveAsync());
        Assert.Equal(StarCitizenStrings.ReplayStatusUnsupported, saver.Status);
    }

    [Fact]
    public void The_real_PC_answers()
    {
        if (!OperatingSystem.IsWindows())
        {
            Assert.Skip("Windows only.");
            return;
        }
        Assert.Equal(IntPtr.Size == 8 ? 40 : 28, Marshal.SizeOf<WindowsReplayPc.Input>());
        var pc = new WindowsReplayPc(["StarCitizen"]);
        Assert.False(pc.IsGameInFront());
        Assert.False(pc.IsDown(F10));
        Assert.NotEmpty(pc.CapturesFolder);
        Assert.Null(pc.ReadLocalAppData(@"OrbitOS-no-such-folder\file.json"));
        Assert.True(pc.IsRunning(System.Diagnostics.Process.GetCurrentProcess().ProcessName));

        var key = @"Software\OrbitOS-Tests-" + Guid.NewGuid().ToString("N");
        try
        {
            pc.WriteNumber(key, "Number", 1);
            using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(key))
            {
                k.SetValue("Bytes", BitConverter.GetBytes(121), Microsoft.Win32.RegistryValueKind.Binary);
                k.SetValue("Text", System.Text.Encoding.Unicode.GetBytes("C:\\Clips\0\0"), Microsoft.Win32.RegistryValueKind.Binary);
            }
            Assert.Equal(1, pc.ReadNumber(key, "Number"));
            Assert.Equal(121, pc.ReadNumber(key, "Bytes"));
            Assert.Equal("C:\\Clips", pc.ReadText(key, "Text"));
            Assert.Null(pc.ReadNumber(key, "Missing"));
        }
        finally
        {
            Microsoft.Win32.Registry.CurrentUser.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        }
    }
}
