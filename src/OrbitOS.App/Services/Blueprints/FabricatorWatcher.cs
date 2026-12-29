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
/// while that is there, reads the name of the selected blueprint. The name is all that is kept.
/// </summary>
public sealed class FabricatorWatcher(IScreenReader screen, BlueprintCatalog catalog, TimeProvider? clock = null) : IDisposable
{
    /// <summary>How often it looks whether the fabricator is open.</summary>
    internal static readonly TimeSpan WaitingPause = TimeSpan.FromSeconds(3);

    /// <summary>How often it reads the name while it is.</summary>
    internal static readonly TimeSpan ReadingPause = TimeSpan.FromMilliseconds(700);

    private readonly ConcurrentQueue<string> _seen = new();
    private CancellationTokenSource? _running;
    private Task _loop = Task.CompletedTask;
    private volatile FabricatorWatch _state;
    private string? _last, _reported;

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

    /// <summary>The next blueprint that was selected at the fabricator, if there is one.</summary>
    public bool TryTake(out string blueprint) => _seen.TryDequeue(out blueprint!);

    private async Task RunAsync(Task previous, CancellationToken ct)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var open = Look(ct);
                if (ct.IsCancellationRequested) break;
                _state = open ? FabricatorWatch.Reading : FabricatorWatch.Waiting;
                await Task.Delay(open ? ReadingPause : WaitingPause, clock ?? TimeProvider.System, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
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

    /// <summary>One look at the screen. True while the fabricator is open.</summary>
    internal bool Look(CancellationToken ct = default)
    {
        if (screen.Read(FabricatorScreen.Heading) is not { } heading || !FabricatorScreen.IsOpen(heading))
        {
            _last = _reported = null;
            return false;
        }
        if (ct.IsCancellationRequested) return false; // turned off meanwhile: don't look again
        var name = screen.Read(FabricatorScreen.Details) is { } details ? FabricatorScreen.SelectedBlueprint(details, catalog) : null;
        // Read the same twice in a row: the first look can catch the screen as it changes.
        if (name is not null && name == _last && name != _reported && !ct.IsCancellationRequested)
        {
            _reported = name;
            _seen.Enqueue(name);
        }
        _last = name;
        return true;
    }

    /// <inheritdoc />
    public void Dispose() => Set(false);
}
