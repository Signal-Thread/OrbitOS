using System.Text;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.Tests;

/// <summary>What one session of the dashboard read or saw must not leak into the next one.</summary>
public sealed class ScSessionBoundaryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
    private static readonly string[] Area18 = ["Stanton", "ArcCorp", "Area18"];
    private static readonly string[] Lorville = ["Stanton", "Hurston", "Lorville"];

    /// <summary>A Game.log whose reading waits until the test lets it go on.</summary>
    private sealed class SlowLog
    {
        private readonly ManualResetEventSlim _go = new();
        private readonly TaskCompletionSource _reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly string _text;

        public SlowLog(string text)
        {
            _text = text;
            Tailer = new GameLogTailer("Game.log", _ =>
            {
                _reading.TrySetResult();
                _go.Wait();
                return new MemoryStream(Encoding.UTF8.GetBytes(_text));
            });
        }

        public GameLogTailer Tailer { get; }
        public Task Reading => _reading.Task;
        public void Release() => _go.Set();
    }

    [Fact]
    public void Another_Game_log_is_followed_without_a_restart()
    {
        var folder = Directory.CreateTempSubdirectory("orbitos-game-");
        try
        {
            var log = Path.Combine(folder.CreateSubdirectory("LIVE").FullName, "Game.log");
            File.WriteAllText(log, "");
            var settings = new OrbitOSSettings { GameLogPath = Path.Combine(folder.FullName, "old.log"), TelemetryPort = 1 };
            using var vm = new StarCitizenViewModel(() => settings);
            settings.GameLogPath = folder.FullName;
            vm.Reconnect();
            Assert.False(vm.IsRunning);   // it was not started

            settings.GameLogPath = Path.Combine(folder.FullName, "old.log");
            vm.Start();
            Assert.EndsWith("old.log", vm.GameLogStatus, StringComparison.Ordinal);
            settings.GameLogPath = folder.FullName;
            vm.Reconnect();
            Assert.Equal("Game.log: " + log, vm.GameLogStatus);

            settings.GameLogPath = Path.Combine(folder.FullName, "no-such-folder");
            vm.Reconnect();
            Assert.Contains("Choose the game folder in Settings", vm.GameLogStatus);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void The_dashboard_follows_the_player_from_LIVE_to_PTU()
    {
        var folder = Directory.CreateTempSubdirectory("orbitos-game-");
        try
        {
            string Log(string channel, int minutes)
            {
                var log = Path.Combine(folder.CreateSubdirectory(channel).FullName, "Game.log");
                File.WriteAllText(log, "");
                File.SetLastWriteTimeUtc(log, DateTime.UtcNow.AddMinutes(minutes));
                return log;
            }

            var live = Log("LIVE", -10);
            using var vm = new StarCitizenViewModel(() => new OrbitOSSettings { GameLogPath = folder.FullName, TelemetryPort = 1 });
            vm.Feeds.GameLogSearchInterval = TimeSpan.FromMilliseconds(5);
            vm.Start();
            Assert.Equal("Game.log: " + live, vm.GameLogStatus);

            var ptu = Log("PTU", 0);
            Assert.True(SpinWait.SpinUntil(() => { vm.Refresh(); return vm.GameLogStatus == "Game.log: " + ptu; }, TimeSpan.FromSeconds(30)));
        }
        finally { folder.Delete(recursive: true); }
    }

    /// <summary>Test servers have their own money and prices, and the player's UEX trade log is real.</summary>
    [Theory]
    [InlineData("LIVE", 1)]
    [InlineData("PTU", 0)]
    public void Only_a_trade_on_the_live_servers_goes_to_the_trade_log(string channel, int trades)
    {
        var folder = Directory.CreateTempSubdirectory("orbitos-game-");
        try
        {
            string Log(string name, int minutes, string text)
            {
                var log = Path.Combine(folder.CreateSubdirectory(name).FullName, "Game.log");
                File.WriteAllText(log, text);
                File.SetLastWriteTimeUtc(log, DateTime.UtcNow.AddMinutes(minutes));
                return log;
            }

            var settings = new OrbitOSSettings { GameLogPath = folder.FullName, TelemetryPort = 1, UseCommunityData = false };
            settings.UexTradeLog.Enabled = true;
            Log("HOTFIX", -10, "");
            using var vm = new StarCitizenViewModel(() => settings) { Clock = () => T0 };
            vm.TradeLog = new ScTradeLogViewModel(() => settings.UexTradeLog, () => throw new InvalidOperationException("No network in tests"),
                () => throw new InvalidOperationException("No network in tests"), () => T0);
            vm.Feeds.GameLogSearchInterval = TimeSpan.FromMilliseconds(5);
            vm.Start();

            var log = Log(channel, 0, "<2026-12-29T12:00:01.000Z> Log started on Tue Dec 29 12:00:01 2026\n"
                + "<2026-12-29T12:00:02.000Z> [Notice] <CEntityComponentCommodityUIProvider::SendCommoditySellRequest> Sending SShopCommoditySellRequest - playerId[1] shopId[4] shopName[SCShop_Trdpst] kioskId[5] amount[215908.000000] resourceGUID[a] autoLoading[0] quantity[28] transactionMode[ResourceContainer] Cargo Box Data:  [boxSize[2] | unitAmount[14]] [Team_CoreGameplayFeatures][Shops][UI]\n"
                + Blueprint("After the trade"));
            Assert.True(SpinWait.SpinUntil(() => { vm.Refresh(); return vm.EventLines.Any(l => l.EndsWith("Blueprint: After the trade", StringComparison.Ordinal)); },
                TimeSpan.FromSeconds(30)));

            Assert.Equal("Game.log: " + log, vm.GameLogStatus);
            Assert.Equal(trades, vm.TradeLog.Entries.Count);
        }
        finally { folder.Delete(recursive: true); }
    }

    private static string Blueprint(string name)
        => $"<2026-12-29T12:00:00.000Z> [Notice] <SHUDEvent_OnNotification> Added notification \"Received Blueprint: {name}: \" [1] to queue. New queue size: 1, MissionId: [00000000-0000-0000-0000-000000000000], ObjectiveId: [] [Team_CoreGameplayFeatures][Missions][Comms]\n";

    [Theory(Timeout = 30_000)]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_read_that_outlives_its_session_brings_nothing_into_the_next(bool switchMode)
    {
        var dev = false;
        var logs = new Queue<SlowLog>([new(Blueprint("Old")), new(Blueprint("New"))]);
        var (old, next) = (logs.ElementAt(0), logs.ElementAt(1));
        var settings = new OrbitOSSettings { GameLogPath = Path.Combine(Path.GetTempPath(), "no-such-Game.log"), TelemetryPort = 1 };
        using var vm = new StarCitizenViewModel(() => settings, () => dev);
        vm.Feeds.OpenGameLog = _ => logs.Dequeue().Tailer;
        vm.Start();
        vm.Refresh();
        await old.Reading;
        var retired = vm.Feeds.Log!.Reading!;

        vm.Stop();
        if (switchMode)
        {
            dev = true;
            vm.Start();
            vm.Refresh();
            vm.Stop();
            dev = false;
        }
        vm.Start();
        vm.Refresh();
        await next.Reading;
        old.Release();
        await retired;   // it has handed over what it read before the next one can
        next.Release();
        while (settings.OwnedBlueprints.Count == 0)
        {
            TestContext.Current.CancellationToken.ThrowIfCancellationRequested();
            await Task.Yield();
            vm.Refresh();
        }
        vm.Refresh();

        Assert.Equal(["New"], settings.OwnedBlueprints.Select(b => b.Name));
    }

    [Fact]
    public void The_place_of_a_trade_is_where_telemetry_put_the_player_at_that_time()
    {
        var places = new ScPlaceHistory();
        Assert.Null(places.At(T0));
        for (var s = 0; s <= 10; s++) places.Observe(Area18, T0.AddSeconds(s));
        for (var s = 60; s <= 70; s++) places.Observe(Lorville, T0.AddSeconds(s));

        Assert.Null(places.At(T0.AddSeconds(-1)));
        Assert.Equal(Area18, places.At(T0.AddSeconds(4.5)));   // a log line read late
        Assert.Null(places.At(T0.AddSeconds(12)));             // on the way
        Assert.Equal(Lorville, places.At(T0.AddSeconds(65)));
        Assert.Equal(Lorville, places.At(T0.AddSeconds(73)));  // still going on, the next frame is due
        Assert.Null(places.At(T0.AddSeconds(76)));             // no frame for too long
    }

    [Fact]
    public void A_drop_ends_what_is_known_until_a_new_frame_arrives()
    {
        var places = new ScPlaceHistory();
        places.Observe(Area18, T0);
        places.Interrupt();
        Assert.Equal(Area18, places.At(T0));
        Assert.Null(places.At(T0.AddSeconds(1)));

        places.Observe(Area18, T0.AddSeconds(3));
        Assert.Null(places.At(T0.AddSeconds(1)));   // not known, even though the place is the same afterwards
        Assert.Equal(Area18, places.At(T0.AddSeconds(3)));

        places.Observe([], T0.AddSeconds(4));       // telemetry does not say
        Assert.Null(places.At(T0.AddSeconds(4)));
        places.Clear();
        Assert.Null(places.At(T0.AddSeconds(3)));
    }
}
