using Nexus.Core.Telemetry;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Services;

/// <summary>What both feeds said at one moment. It does not change when the feeds go on.</summary>
internal sealed record FeedReading(ScTelemetryStatus Status, ScTelemetrySnapshot Snapshot)
{
    /// <summary>What went wrong with the telemetry last, for the player to read.</summary>
    public string? Error { get; init; }
    public int Port { get; init; } = ScTelemetryProbe.DefaultPort;
    public bool HasPassphrase { get; init; }
    public bool LogExists { get; init; }
    public bool LogFailing { get; init; }
    /// <summary>What was new in Game.log since the reading before.</summary>
    public IReadOnlyList<GameLogEvent> LogEvents { get; init; } = [];
}

/// <summary>A connection to the game's telemetry.</summary>
internal interface ITelemetryStream
{
    ScTelemetryStatus Status { get; }
    ScTelemetrySnapshot Snapshot { get; }
    string? LastError { get; }
    Task RunAsync(CancellationToken ct);
}

/// <summary>
/// The feeds of one session of the dashboard: the game's telemetry and its Game.log, or the sample feed in developer
/// mode. A session begins with <see cref="Start"/> and ends with <see cref="Stop"/>; each has feeds of its own, so
/// nothing that is still on its way when it ends reaches the next one. UI thread only.
/// </summary>
internal sealed class GameFeeds(Func<OrbitOSSettings> settings, Func<bool> devMode) : IDisposable
{
    private CancellationTokenSource? _session;
    private ITelemetryStream? _telemetry;
    private GameLogFeed? _log;
    private int? _port;
    private LogWatch? _watch;

    /// <summary>Connects to the telemetry on this port.</summary>
    public Func<int, ITelemetryStream> OpenTelemetry { get; set; } = port => new GameTelemetry(port, () => GameConnection.Passphrase(settings()));
    public Func<string, GameLogTailer> OpenGameLog { get; set; } = path => new GameLogTailer(path);
    public Func<ScSampleFeed> OpenSample { get; set; } = () => new ScSampleFeed();

    /// <summary>Finds the Game.log for the player's choice. Asked again now and then, on the thread pool.</summary>
    public Func<string?, string?> FindGameLog { get; set; } = GameLogPaths.Resolve;
    public TimeSpan GameLogSearchInterval { get; set; } = TimeSpan.FromSeconds(15);

    public bool IsRunning => _session is not null;

    /// <summary>Whether this session, or the last one, is on sample data.</summary>
    public bool IsSample { get; private set; }

    /// <summary>Developer mode is not what it was when the session started.</summary>
    public bool ModeChanged => devMode() != IsSample;

    /// <summary>The player now plays another channel or install than when the session started, or the first log appeared.</summary>
    public bool GameLogMoved => _watch?.Moved == true;

    /// <summary>Cancelled when the session ends.</summary>
    public CancellationToken Ended => _session?.Token ?? new CancellationToken(canceled: true);

    public ScSampleFeed? Sample { get; private set; }

    /// <summary>The Game.log being followed, or null.</summary>
    public string? LogPath { get; private set; }

    internal GameLogFeed? Log => _log;

    public int Port => _port ?? GameConnection.Port(settings());
    public bool IsConnected => _telemetry?.Status == ScTelemetryStatus.Connected;

    /// <summary>The game's latest telemetry; never sample data.</summary>
    public ScTelemetrySnapshot? LiveSnapshot => _telemetry?.Snapshot;
    public ScTelemetrySnapshot? Snapshot => Sample?.Snapshot ?? LiveSnapshot;

    /// <summary>Starts a session. False: one runs already.</summary>
    public bool Start()
    {
        if (IsRunning) return false;
        _session = new CancellationTokenSource();
        IsSample = devMode();
        if (IsSample)
        {
            Sample = OpenSample();
            return true;
        }

        _port = GameConnection.Port(settings());
        var (stream, ended) = (OpenTelemetry(_port.Value), _session.Token);
        _telemetry = stream;
        Task.Run(() => stream.RunAsync(ended), CancellationToken.None).Forget("Game telemetry: stream");
        var choice = settings().GameLogPath;
        LogPath = FindGameLog(choice);
        if (LogPath is not null) _log = new GameLogFeed(OpenGameLog(LogPath));
        var watch = _watch = new LogWatch(LogPath);
        var (find, interval) = (FindGameLog, GameLogSearchInterval);
        Task.Run(() => watch.RunAsync(() => find(choice), interval, ended), CancellationToken.None).Forget("Game.log: look for a newer one");
        return true;
    }

    /// <summary>Ends the session. False: none was running.</summary>
    public bool Stop()
    {
        if (_session is null) return false;
        _session.Cancel();
        _session.Dispose();
        _session = null;
        _telemetry = null;
        _log = null;   // a read that is still running keeps what it brings to itself
        Sample = null;
        LogPath = null;
        _watch = null;
        _port = null;
        return true;
    }

    /// <summary>What the game says now, with the log lines since the last call. Null when stopped or on sample data.</summary>
    public FeedReading? Read()
    {
        if (_telemetry is not { } telemetry) return null;
        // The log after the telemetry: what a line says about a place or a balance is judged by the frames before it.
        return new FeedReading(telemetry.Status, telemetry.Snapshot)
        {
            Error = telemetry.LastError,
            Port = Port,
            HasPassphrase = GameConnection.LastPassphrase is not null,
            LogEvents = _log?.Take() ?? [],
            LogExists = _log?.Exists == true,
            LogFailing = _log?.IsFailing == true,
        };
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    /// <summary>Looks whether another Game.log than <paramref name="followed"/> is the one to follow.</summary>
    private sealed class LogWatch(string? followed)
    {
        private volatile bool _moved;

        public bool Moved => _moved;

        public async Task RunAsync(Func<string?> find, TimeSpan interval, CancellationToken ended)
        {
            using var timer = new PeriodicTimer(interval);
            while (!_moved && await WaitAsync(timer, ended))
            {
                try { _moved = find() is { } found && Replaces(found); }
                catch (Exception ex) { Failures.Report("Game.log: look for a newer one", ex); }   // a drive that is not ready now may be later
            }
        }

        // Two games that run side by side both keep writing, and must not take turns.
        private bool Replaces(string found) => followed is null || found != followed
            && File.GetLastWriteTimeUtc(found) - File.GetLastWriteTimeUtc(followed) > TimeSpan.FromMinutes(1);

        private static async Task<bool> WaitAsync(PeriodicTimer timer, CancellationToken ended)
        {
            try { return await timer.WaitForNextTickAsync(ended); }
            catch (OperationCanceledException) { return false; }
        }
    }

    private sealed class GameTelemetry(int port, Func<ScTelemetryPassphrase?> passphrase) : ITelemetryStream
    {
        private readonly ScTelemetryClient _client = new(ScTelemetryProbe.DefaultHost, port, passphrase);

        public ScTelemetryStatus Status => _client.Status;
        public ScTelemetrySnapshot Snapshot => _client.Snapshot;
        public string? LastError => _client.LastError;
        public Task RunAsync(CancellationToken ct) => _client.RunAsync(ct);
    }
}
