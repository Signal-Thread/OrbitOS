using System.Text;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Tests;

/// <summary>One session's two feeds: what starts them, what ends them, and what one reading holds.</summary>
public sealed class GameFeedsTests
{
    private sealed class FakeStream : ITelemetryStream
    {
        public ScTelemetryStatus Status { get; set; } = ScTelemetryStatus.Connecting;
        public ScTelemetrySnapshot Snapshot { get; set; } = ScTelemetrySnapshot.Empty;
        public string? LastError { get; set; }
        public TaskCompletionSource<CancellationToken> Running { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task RunAsync(CancellationToken ct)
        {
            Running.TrySetResult(ct);
            return Task.CompletedTask;
        }
    }

    private readonly OrbitOSSettings _settings = new() { GameLogPath = Path.Combine(Path.GetTempPath(), "no-such-Game.log"), TelemetryPort = 4711 };
    private readonly List<FakeStream> _streams = [];
    private readonly List<int> _ports = [];
    private bool _dev;

    private GameFeeds Create() => new(() => _settings, () => _dev)
    {
        OpenTelemetry = port =>
        {
            _ports.Add(port);
            _streams.Add(new FakeStream());
            return _streams[^1];
        },
        OpenGameLog = path => new GameLogTailer(path, _ => new MemoryStream(Encoding.UTF8.GetBytes(""))),
    };

    [Fact(Timeout = 30_000)]
    public async Task Stopping_ends_the_stream_and_forgets_what_it_brought()
    {
        using var feeds = Create();
        Assert.False(feeds.IsRunning);
        Assert.Null(feeds.Read());

        Assert.True(feeds.Start());
        Assert.False(feeds.Start());   // it runs already
        var ct = await _streams.Single().Running.Task;
        Assert.False(ct.IsCancellationRequested || TestContext.Current.CancellationToken.IsCancellationRequested);
        _streams[0].Status = ScTelemetryStatus.Connected;
        Assert.True(feeds.IsConnected);

        Assert.True(feeds.Stop());
        Assert.False(feeds.Stop());
        Assert.True(ct.IsCancellationRequested);
        Assert.False(feeds.IsRunning || feeds.IsConnected);
        Assert.Null(feeds.Read());
        Assert.Null(feeds.Snapshot);
        Assert.Null(feeds.LogPath);

        feeds.Start();
        Assert.Equal(2, _streams.Count);   // a session never takes over the stream of the one before
        Assert.Equal([4711, 4711], _ports);
    }

    [Theory]
    [InlineData(null, 0, true)]      // none was there when the session started
    [InlineData("LIVE", 5, true)]
    [InlineData("LIVE", 0, false)]   // both are being written
    [InlineData("PTU", 0, false)]
    public void A_session_notices_that_the_player_moved_to_another_log(string? followed, int minutesLater, bool moved)
    {
        var folder = Directory.CreateTempSubdirectory("orbitos-feeds-");
        try
        {
            string At(string channel) => Path.Combine(folder.FullName, channel);
            var now = DateTime.UtcNow;
            foreach (var (channel, time) in new[] { ("LIVE", now), ("PTU", now.AddMinutes(minutesLater)) })
            {
                File.WriteAllText(At(channel), "");
                File.SetLastWriteTimeUtc(At(channel), time);
            }
            var searches = 0;
            using var feeds = Create();
            feeds.GameLogSearchInterval = TimeSpan.FromMilliseconds(1);
            feeds.FindGameLog = _ => Interlocked.Increment(ref searches) == 1 ? followed is null ? null : At(followed) : At("PTU");

            feeds.Start();
            Assert.False(feeds.GameLogMoved && Volatile.Read(ref searches) == 1);
            Assert.True(SpinWait.SpinUntil(() => feeds.GameLogMoved || Volatile.Read(ref searches) > 5, TimeSpan.FromSeconds(30)));

            Assert.Equal(moved, feeds.GameLogMoved);
            feeds.Stop();
            Assert.False(feeds.GameLogMoved);
        }
        finally { folder.Delete(recursive: true); }
    }

    [Fact]
    public void A_search_that_fails_does_not_end_the_watch()
    {
        var searches = 0;
        using var feeds = Create();
        feeds.GameLogSearchInterval = TimeSpan.FromMilliseconds(1);
        feeds.FindGameLog = _ => Interlocked.Increment(ref searches) switch
        {
            1 => null,
            2 => throw new IOException("The drive is not ready."),
            _ => "Game.log",
        };
        feeds.Start();
        Assert.True(SpinWait.SpinUntil(() => feeds.GameLogMoved, TimeSpan.FromSeconds(30)));
    }

    [Fact(Timeout = 30_000)]
    public async Task A_reading_says_what_the_log_brought_and_whether_it_can_be_read()
    {
        Func<Stream> open = () => throw new FileNotFoundException();
        using var feeds = Create();
        feeds.OpenGameLog = path => new GameLogTailer(path, _ => open());
        feeds.Start();
        async Task<FeedReading> NextAsync()
        {
            var before = feeds.Read()!.LogEvents;
            await feeds.Log!.Reading!.WaitAsync(TestContext.Current.CancellationToken);
            var reading = feeds.Read()!;
            return reading with { LogEvents = [.. before, .. reading.LogEvents] };
        }

        var missing = await NextAsync();
        Assert.False(missing.LogExists || missing.LogFailing);

        open = () => throw new UnauthorizedAccessException();
        FeedReading unreadable;
        do unreadable = await NextAsync(); while (!unreadable.LogFailing);
        Assert.True(unreadable.LogExists);

        open = () => new MemoryStream(Encoding.UTF8.GetBytes("<2026-12-29T12:00:00.000Z> Log started on Tue Dec 29 12:00:00 2026\n"));
        FeedReading good;
        do good = await NextAsync(); while (good.LogFailing);
        Assert.True(good.LogExists);
        Assert.False(good.LogFailing);
        Assert.IsType<LogStarted>(Assert.Single(good.LogEvents));
    }

    [Fact]
    public void A_reading_does_not_change_when_the_feed_goes_on()
    {
        using var feeds = Create();
        feeds.Start();
        var first = ScTelemetrySnapshot.Empty with { Frames = 1 };
        (_streams[0].Status, _streams[0].Snapshot, _streams[0].LastError) = (ScTelemetryStatus.Unauthenticated, first, "refused");

        var reading = feeds.Read()!;
        (_streams[0].Status, _streams[0].Snapshot) = (ScTelemetryStatus.Connected, first with { Frames = 2 });

        Assert.Equal((ScTelemetryStatus.Unauthenticated, "refused", 4711), (reading.Status, reading.Error, reading.Port));
        Assert.Same(first, reading.Snapshot);
        Assert.Equal(2, feeds.Read()!.Snapshot.Frames);
    }

    [Fact]
    public void Developer_mode_connects_to_nothing_and_is_noticed_when_it_changes()
    {
        _dev = true;
        using var feeds = Create();
        Assert.True(feeds.ModeChanged);
        feeds.Start();
        Assert.True(feeds.IsSample);
        Assert.False(feeds.ModeChanged);
        Assert.Empty(_streams);
        Assert.Null(feeds.LogPath);
        Assert.Null(feeds.Read());
        Assert.Null(feeds.LiveSnapshot);
        Assert.Same(feeds.Sample!.Snapshot, feeds.Snapshot);

        _dev = false;
        Assert.True(feeds.ModeChanged);
        Assert.True(feeds.IsSample);   // until it starts again
        feeds.Stop();
        feeds.Start();
        Assert.False(feeds.IsSample || feeds.ModeChanged);
        Assert.Single(_streams);
        Assert.Equal(_settings.GameLogPath, feeds.LogPath);
    }
}
