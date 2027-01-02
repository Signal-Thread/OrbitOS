using System.Collections.Concurrent;

namespace OrbitOS.App.Services.ScreenReading;

/// <summary>What a screen reader is doing.</summary>
public enum ScreenWatch
{
    /// <summary>It is off, and nothing is looked at for it.</summary>
    Off,

    /// <summary>It looks now and then, while the game is in front, whether its screen is open.</summary>
    Waiting,

    /// <summary>Its screen is open, and it reads it.</summary>
    Reading,

    /// <summary>It stopped because reading the screen failed.</summary>
    Failed,
}

/// <summary>One screen in the game that can be read: where to look for it, and what it says. <see cref="ScreenReaders"/> runs them.</summary>
public abstract class ScreenPage
{
    private volatile CancellationTokenSource? _on;
    private volatile bool _open;

    /// <summary>The player has it on.</summary>
    internal bool IsOn => _on is not null;

    /// <summary>When it is to be looked at next, in the clock's timestamps.</summary>
    internal long Due { get; set; }

    /// <summary>How long after a look the next one is.</summary>
    internal virtual TimeSpan Pause => IsOpen ? ScreenReaders.ReadingPause : ScreenReaders.WaitingPause;

    /// <summary>It was open at the last look.</summary>
    internal bool IsOpen => _open;

    /// <summary>Turns it on or off. What it had read but nobody took is dropped.</summary>
    internal void Turn(bool on)
    {
        _on?.Cancel();
        Clear();
        _open = false;
        Due = 0;
        _on = on ? new CancellationTokenSource() : null;
    }

    /// <summary>One look at the screen.</summary>
    internal void Look(IScreenReader screen)
    {
        if (_on is not { } on) return;
        var open = Look(screen, on.Token);
        if (!on.IsCancellationRequested) _open = open;
    }

    /// <summary>
    /// One look at the screen: true while the page is open. What it reads beyond the first part is read only while
    /// <paramref name="ct"/> is not cancelled, which says that the player turned it off.
    /// </summary>
    internal abstract bool Look(IScreenReader screen, CancellationToken ct);

    /// <summary>Drops what nobody took.</summary>
    private protected abstract void Clear();
}

/// <summary>A page that reports what it read as <typeparamref name="T"/>.</summary>
public abstract class ScreenPage<T> : ScreenPage where T : class
{
    private readonly ConcurrentQueue<T> _seen = new();
    private readonly Lock _gate = new();   // the player turns it off on another thread than the one that reads
    private T? _last, _reported;

    /// <summary>The next thing that was read, if there is one.</summary>
    public bool TryTake(out T seen) => _seen.TryDequeue(out seen!);

    /// <summary>What was reported last, while the page still says it; null once it says something else, or nothing certain.</summary>
    internal T? Shown
    {
        get { lock (_gate) return _reported is not null && _last is not null && Same(_last, _reported) ? _reported : null; }
    }

    /// <summary>Whether two reads say the same.</summary>
    private protected virtual bool Same(T a, T b) => a.Equals(b);

    /// <summary>
    /// Reports what was read, once, when it was read the same twice in a row: the first look can catch the screen as it
    /// changes. Null: nothing could be read for certain.
    /// </summary>
    private protected void Note(T? read, CancellationToken ct)
    {
        lock (_gate)
        {
            if (ct.IsCancellationRequested) return;
            if (read is not null && _last is not null && Same(read, _last) && (_reported is null || !Same(read, _reported)))
            {
                _reported = read;
                _seen.Enqueue(read);
            }
            _last = read;
        }
    }

    /// <summary>
    /// Reports this, unless the page was turned off since: <see cref="ScreenPage.Turn"/> cancels first and then drops what nobody
    /// took, so nothing read before it can turn up after it.
    /// </summary>
    internal void Publish(T read, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!ct.IsCancellationRequested) _seen.Enqueue(read);
        }
    }

    /// <summary>The page is not open, so the next thing read is news again.</summary>
    private protected bool Closed()
    {
        lock (_gate) _last = _reported = null;
        return false;
    }

    private protected sealed override void Clear()
    {
        lock (_gate)
        {
            _seen.Clear();
            _last = _reported = null;
        }
    }
}
