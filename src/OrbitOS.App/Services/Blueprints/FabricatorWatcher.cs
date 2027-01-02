using System.Collections.Concurrent;
using Nexus.Core.Telemetry;

namespace OrbitOS.App.Services.Blueprints;

/// <summary>What the fabricator watcher is doing.</summary>
public enum FabricatorWatch
{
    /// <summary>It is off, and nothing looks at the screen.</summary>
    Off,

    /// <summary>It looks for the fabricator now and then, while the game is in front.</summary>
    Waiting,

    /// <summary>The fabricator is open, and it reads the name of the selected blueprint.</summary>
    Reading,

    /// <summary>It stopped because reading the screen failed.</summary>
    Failed,
}

/// <summary>
/// Only while the player has turned it on: looks for the fabricator's heading in the top left of the game's window, and
/// while the fabricator is open, reads the name of the selected blueprint. The name, or the text in its place,
/// is all that is kept.
/// </summary>
public sealed class FabricatorWatcher(IScreenReader screen, BlueprintCatalog catalog, TimeProvider? clock = null) : IDisposable
{
    /// <summary>How long after a look at another screen of the game it looks for the fabricator again.</summary>
    internal static readonly TimeSpan WaitingPause = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long after it read the name it does so again, and after the game was not in front it checks whether it is now,
    /// which takes no picture.
    /// </summary>
    internal static readonly TimeSpan ReadingPause = TimeSpan.FromMilliseconds(400);

    /// <summary>How many looks in a row may leave out the heading.</summary>
    private const int MaxLooksWithoutHeading = 2;

    private readonly ConcurrentQueue<FabricatorSelection> _seen = new();
    private readonly Lock _gate = new();   // the player turns it off on another thread than the one that reads
    private CancellationTokenSource? _running;
    private Task _loop = Task.CompletedTask;
    private volatile FabricatorWatch _state;
    private FabricatorSelection? _last, _reported;
    private int _looksWithoutHeading;

    /// <summary>The one for this PC; away from Windows it is not supported and does nothing.</summary>
    public static FabricatorWatcher CreateForPlatform(IReadOnlyList<string> gameProcessNames)
        => new(OperatingSystem.IsWindows() ? new WindowsScreenReader(gameProcessNames) : new NoScreenReader(), BlueprintCatalog.Default);

    /// <summary>Whether this PC can do it.</summary>
    public bool IsSupported => screen.IsSupported;

    /// <summary>What it is doing.</summary>
    public FabricatorWatch State => _running is null ? FabricatorWatch.Off : _state;

    /// <summary>Turns it on or off. Turning it off and on again retries after a failure.</summary>
    public void Set(bool on)
    {
        on &= screen.IsSupported;
        if (on == _running is not null) return;
        if (on)
        {
            var running = _running = new CancellationTokenSource();
            _state = FabricatorWatch.Waiting;
            var previous = _loop;
            _loop = Task.Run(() => RunAsync(previous, running.Token), CancellationToken.None);
            _loop.Forget("Blueprints: watch the fabricator");
        }
        else
        {
            _running!.Cancel();
            _running = null;
            lock (_gate) _seen.Clear();
        }
    }

    /// <summary>The next thing that was selected at the fabricator, if there is one.</summary>
    public bool TryTake(out FabricatorSelection selected) => _seen.TryDequeue(out selected!);

    private async Task RunAsync(Task previous, CancellationToken ct)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        Closed(WaitingPause);   // nothing is known from before it was turned off
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var open = Look(ct);
                if (ct.IsCancellationRequested) break;
                _state = open ? FabricatorWatch.Reading : FabricatorWatch.Waiting;
                await Task.Delay(Pause, clock ?? TimeProvider.System, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
        catch (Exception ex)
        {
            // Every look would fail the same way, so stop instead of filling the log. The card says so.
            Failures.Report("Blueprints: read the fabricator screen", ex);
            if (!ct.IsCancellationRequested) _state = FabricatorWatch.Failed;
        }
        finally
        {
            screen.Dispose();
        }
    }

    /// <summary>How long after the last look the next one is.</summary>
    internal TimeSpan Pause { get; private set; } = WaitingPause;

    /// <summary>One look at the screen. True while the fabricator is open.</summary>
    internal bool Look(CancellationToken ct = default)
    {
        // While a blueprint stays selected, most looks leave out the heading: reading it takes time in which the player's
        // next choice would go unread. Another screen can look like the panel, so it is never left out for long.
        var checkedNow = _last is not { Known: true } || _looksWithoutHeading >= MaxLooksWithoutHeading;
        if (checkedNow && HeadingIsThere() is var there and not true) return Closed(there is null ? ReadingPause : WaitingPause);
        if (!checkedNow) _looksWithoutHeading++;
        Pause = ReadingPause;

        // Read the same twice in a row: the first look can catch the screen as it changes. The second is taken at once,
        // because the player may be clicking through the list.
        for (var read = 0; read < 2; read++)
        {
            if (ct.IsCancellationRequested) return false; // turned off meanwhile: don't look again
            if (!TryRead(ct, out var selected)) return Closed(ReadingPause);
            var same = selected == _last;
            _last = selected;
            if (selected is null || selected == _reported) break;
            if (!same) continue;
            if (!checkedNow)
            {
                if (ct.IsCancellationRequested) return false;
                // Nothing new is reported from a screen that is not the fabricator. When the player has just left the game
                // there is no telling, and a blueprint still counts.
                var still = HeadingIsThere();
                if (still is null && selected.Known) Publish(selected, ct);
                if (still is not true) return Closed(still is null ? ReadingPause : WaitingPause);
                Pause = TimeSpan.Zero;   // that took as long as a pause
            }
            _reported = selected;
            Publish(selected, ct);
            break;
        }
        if (_looksWithoutHeading >= MaxLooksWithoutHeading) Pause = TimeSpan.Zero;   // the next look takes longer
        return true;
    }

    /// <summary>Whether the fabricator's heading is on the screen, or null when the game is not in front.</summary>
    private bool? HeadingIsThere()
    {
        _looksWithoutHeading = 0;
        return screen.Read(FabricatorScreen.Heading) is { } heading ? FabricatorScreen.IsOpen(heading) : null;
    }

    /// <summary>
    /// Hands over what was read, unless the reader was turned off since. <see cref="Set"/> cancels first and then empties
    /// the queue, so nothing read before it can turn up after it.
    /// </summary>
    internal void Publish(FabricatorSelection selected, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!ct.IsCancellationRequested) _seen.Enqueue(selected);
        }
    }

    /// <summary>Reads what is selected. False when the game is not in front any more.</summary>
    private bool TryRead(CancellationToken ct, out FabricatorSelection? selected)
    {
        selected = null;
        if (screen.Read(FabricatorScreen.Name) is not { } name) return false;
        selected = FabricatorScreen.Selected(name, catalog, isPart: true);
        if (selected is { Known: true } || ct.IsCancellationRequested) return true;
        // Not there, or not all of it: the name has more lines, or the window another shape.
        if (screen.Read(FabricatorScreen.Details) is not { } details) return false;
        selected = FabricatorScreen.Selected(details, catalog) ?? selected;
        return true;
    }

    /// <summary>The fabricator is not open, so what is selected next is news again.</summary>
    private bool Closed(TimeSpan pause)
    {
        _last = _reported = null;
        Pause = pause;
        return false;
    }

    /// <inheritdoc />
    public void Dispose() => Set(false);
}
