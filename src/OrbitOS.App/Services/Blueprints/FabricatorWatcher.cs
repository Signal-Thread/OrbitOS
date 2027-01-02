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

    private readonly ConcurrentQueue<FabricatorSelection> _seen = new();
    private CancellationTokenSource? _running;
    private Task _loop = Task.CompletedTask;
    private volatile FabricatorWatch _state;
    private FabricatorSelection? _last, _reported;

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
            _seen.Clear();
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
        // A blueprint that is still selected is enough to know that the fabricator is open. Reading the heading each time
        // too would leave the player's next choices unread for longer.
        if (_last is not { Known: true })
        {
            if (screen.Read(FabricatorScreen.Heading) is not { } heading) return Closed(ReadingPause);
            if (!FabricatorScreen.IsOpen(heading)) return Closed(WaitingPause);
        }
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
            if (ct.IsCancellationRequested) return false;
            _reported = selected;
            _seen.Enqueue(selected);
            break;
        }
        Pause = ReadingPause;
        return true;
    }

    /// <summary>Reads what is selected. False when the game is not in front any more.</summary>
    private bool TryRead(CancellationToken ct, out FabricatorSelection? selected)
    {
        selected = null;
        if (screen.Read(FabricatorScreen.Name) is not { } name) return false;
        selected = FabricatorScreen.Selected(name, catalog);
        if (selected is { Known: true } || ct.IsCancellationRequested) return true;
        // Not there, or not all of it: the window may have another shape.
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
