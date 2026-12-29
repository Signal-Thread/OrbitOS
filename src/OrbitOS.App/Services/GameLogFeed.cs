using Nexus.Core.Telemetry;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.Services;

/// <summary>
/// Follows Game.log for one session of the dashboard. Reading runs off the UI thread and can be slow (the first read
/// replays the whole file), so each session has its own feed: what a read that outlived its session still brings stays
/// here, where nobody takes it.
/// </summary>
internal sealed class GameLogFeed(GameLogTailer tailer)
{
    /// <summary>Failed reads in a row before the player is told; one can fail by chance while the game writes.</summary>
    private const int FailuresBeforeAlert = 3;

    private readonly object _lock = new();
    private IReadOnlyList<GameLogEvent> _pending = [];
    private Task? _reading;
    private int _failures;
    private volatile bool _exists = true;

    /// <summary>The Game.log being followed.</summary>
    public string Path => tailer.Path;

    /// <summary>The read that was started last, or null.</summary>
    internal Task? Reading => _reading;

    /// <summary>False when the last read found no file.</summary>
    public bool Exists => _exists;

    /// <summary>The file is there but could not be read several times in a row.</summary>
    public bool IsFailing => Volatile.Read(ref _failures) >= FailuresBeforeAlert;

    /// <summary>UI thread: what was read since the last call. Starts the next read, unless one is still running.</summary>
    public IReadOnlyList<GameLogEvent> Take()
    {
        IReadOnlyList<GameLogEvent> ready;
        lock (_lock) (ready, _pending) = (_pending, []);
        if (_reading is null or { IsCompleted: true }) _reading = Task.Run(Read);
        return ready;
    }

    /// <summary>Reads what is new in the file.</summary>
    internal void Read()
    {
        try
        {
            var events = tailer.Poll();
            _exists = tailer.OpenError is not (FileNotFoundException or DirectoryNotFoundException);
            if (_exists && tailer.OpenError is { } error)
            {
                Interlocked.Increment(ref _failures);
                Failures.Report("Game.log: open", error);
            }
            else Volatile.Write(ref _failures, 0);
            if (events.Count == 0) return;
            lock (_lock) _pending = _pending.Count == 0 ? events : [.. _pending, .. events];
        }
        catch (Exception ex)
        {
            Interlocked.Increment(ref _failures);
            Failures.Report("Game.log: read", ex);
        }
    }
}
