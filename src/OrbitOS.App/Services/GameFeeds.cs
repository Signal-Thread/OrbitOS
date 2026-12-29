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

    /// <summary>Connects to the telemetry on this port.</summary>
    public Func<int, ITelemetryStream> OpenTelemetry { get; set; } = port => new GameTelemetry(port, () => GameConnection.Passphrase(settings()));
    public Func<string, GameLogTailer> OpenGameLog { get; set; } = path => new GameLogTailer(path);
    public Func<ScSampleFeed> OpenSample { get; set; } = () => new ScSampleFeed();

    public bool IsRunning => _session is not null;

    /// <summary>Whether this session, or the last one, is on sample data.</summary>
    public bool IsSample { get; private set; }

    /// <summary>Developer mode is not what it was when the session started.</summary>
    public bool ModeChanged => devMode() != IsSample;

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
        LogPath = GameLogPaths.Resolve(settings().GameLogPath);
        if (LogPath is not null) _log = new GameLogFeed(OpenGameLog(LogPath));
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

    private sealed class GameTelemetry(int port, Func<ScTelemetryPassphrase?> passphrase) : ITelemetryStream
    {
        private readonly ScTelemetryClient _client = new(ScTelemetryProbe.DefaultHost, port, passphrase);

        public ScTelemetryStatus Status => _client.Status;
        public ScTelemetrySnapshot Snapshot => _client.Snapshot;
        public string? LastError => _client.LastError;
        public Task RunAsync(CancellationToken ct) => _client.RunAsync(ct);
    }
}
