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
