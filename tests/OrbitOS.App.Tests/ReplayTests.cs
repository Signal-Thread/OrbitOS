using System.Runtime.InteropServices;
using Nexus.Core.Telemetry;
using OrbitOS.App.Services.Replay;
using OrbitOS.App.Settings;
using OrbitOS.App.Telemetry;
using OrbitOS.App.ViewModels;
using Sc.Game.Telemetry.V1;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;
using EventType = Sc.Game.Telemetry.V1.GameEvent.Types.GameEventType;

namespace OrbitOS.App.Tests;

/// <summary>Saving the Windows instant replay when the player is downed or killed.</summary>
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
                SaveReplay = () => { Saved++; return Task.CompletedTask; },
            };
            if (sample) Vm.Start();
            else Frame(); // the first frame only sets where counting starts
        }

        public OrbitOSSettings Settings { get; }
        public StarCitizenViewModel Vm { get; }
        public DateTimeOffset Now { get; private set; } = T0;
        public int Saved { get; private set; }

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

        public void Dispose() => Vm.Dispose();
    }

    [Fact]
    public void Off_by_default_and_reported_as_a_feature_state()
    {
        Assert.False(new OrbitOSSettings().SaveReplayOnDeath);
        Assert.True(FeatureStates.Capture(new OrbitOSSettings { SaveReplayOnDeath = true })["replay_on_death"]);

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

    private sealed class FakeReplay(params ReplayRequest[] answers) : IInstantReplay
    {
        public bool WritesClip { get; init; } = true;
        public int Requests { get; private set; }
        public bool IsSupported => true;
        public ReplayRequest Request() => answers[Math.Min(Requests++, answers.Length - 1)];
        public bool HasClipSince(DateTimeOffset since) => WritesClip && since == T0 + ReplaySaver.Aftermath;
    }

    private static bool Prompting => UserPrompts.Current.Any(p => p.Key == ReplaySaver.Area);

    [Fact]
    public async Task The_player_is_told_when_no_clip_appears_until_one_does()
    {
        Assert.False(await new ReplaySaver(new FakeReplay(ReplayRequest.Sent) { WritesClip = false }, new SkippingClock()).SaveAsync());
        Assert.True(Prompting);

        Assert.True(await new ReplaySaver(new FakeReplay(ReplayRequest.Sent), new SkippingClock()).SaveAsync());
        Assert.False(Prompting);
    }

    [Fact]
    public async Task Held_keys_are_waited_for_but_not_for_ever()
    {
        var letGo = new FakeReplay(ReplayRequest.KeysHeld, ReplayRequest.KeysHeld, ReplayRequest.Sent);
        Assert.True(await new ReplaySaver(letGo, new SkippingClock()).SaveAsync());
        Assert.Equal(3, letGo.Requests);

        Assert.False(await new ReplaySaver(new FakeReplay(ReplayRequest.KeysHeld), new SkippingClock()).SaveAsync());
    }

    [Fact]
    public async Task Nothing_is_retried_while_another_window_is_in_front()
    {
        var replay = new FakeReplay(ReplayRequest.GameNotInFront);
        Assert.False(await new ReplaySaver(replay, new SkippingClock()).SaveAsync());
        Assert.Equal(1, replay.Requests);
    }

    [Fact]
    public void The_shortcut_leaves_keys_the_player_holds_alone()
    {
        const ushort win = 0x5B, alt = 0x12, g = 0x47;
        Assert.Equal([(win, false), (alt, false), (g, false), (g, true), (alt, true), (win, true)], GameBarReplay.Chord(false, false));
        Assert.Equal([(win, false), (g, false), (g, true), (win, true)], GameBarReplay.Chord(altHeld: true, winHeld: false));
    }

    [Fact]
    public void The_key_event_has_the_size_Windows_expects()
        => Assert.Equal(IntPtr.Size == 8 ? 40 : 28, Marshal.SizeOf<GameBarReplay.Input>());

    [Fact]
    public void Only_a_new_clip_counts()
    {
        var dir = Directory.CreateTempSubdirectory("orbitos-captures-");
        try
        {
            var clip = Path.Combine(dir.FullName, "Star Citizen.mp4");
            File.WriteAllText(clip, "");
            File.SetLastWriteTimeUtc(clip, T0.UtcDateTime);
            Assert.True(GameBarReplay.HasClipSince(dir.FullName, T0));
            Assert.False(GameBarReplay.HasClipSince(dir.FullName, T0.AddSeconds(1)));
            Assert.False(GameBarReplay.HasClipSince(Path.Combine(dir.FullName, "missing"), T0));
        }
        finally
        {
            dir.Delete(recursive: true);
        }
    }
}
