using Nexus.Core.Telemetry;
using OrbitOS.App.Services.Blueprints;
using OrbitOS.App.Services.Contracts;
using OrbitOS.App.Services.Mining;
using OrbitOS.App.Services.Reputation;

namespace OrbitOS.App.Services.ScreenReading;

/// <summary>
/// Reads the screens the player has turned on, each on its own switch, one after the other on one background task. With
/// none on, nothing looks at the screen. UI thread only, except for what <see cref="RunAsync"/> does.
/// </summary>
public sealed class ScreenReaders : IDisposable
{
    /// <summary>How long after a look at a screen that is not open the next one is.</summary>
    internal static readonly TimeSpan WaitingPause = TimeSpan.FromSeconds(3);

    /// <summary>How long after a look at an open one the next one is.</summary>
    internal static readonly TimeSpan ReadingPause = TimeSpan.FromMilliseconds(700);

    /// <summary>How often it checks whose turn it is. Short, so that one just turned on, or in a hurry, does not wait.</summary>
    internal static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);

    private readonly IScreenReader _screen;
    private readonly ScreenPage[] _pages;
    private CancellationTokenSource? _running;
    private Task _loop = Task.CompletedTask;
    private volatile bool _failed;

    /// <param name="screen">Reads the game's window.</param>
    public ScreenReaders(IScreenReader screen)
    {
        _screen = screen;
        _pages = [Fabricator, Reputation, Signature, Refinery, Contract, Salvage];
    }

    /// <summary>The ones for this PC; away from Windows they are not supported and do nothing.</summary>
    public static ScreenReaders CreateForPlatform(IReadOnlyList<string> gameProcessNames)
        => new(OperatingSystem.IsWindows() ? new WindowsScreenReader(gameProcessNames) : new NoScreenReader());

    /// <summary>The blueprint selected at the fabricator.</summary>
    public FabricatorPage Fabricator { get; } = new(BlueprintCatalog.Default);

    /// <summary>The ranks on the mobiGlas reputation page.</summary>
    public ReputationPage Reputation { get; } = new(ReputationLadders.Default);

    /// <summary>The signature on the scanner.</summary>
    public SignaturePage Signature { get; } = new();

    /// <summary>The jobs at a refinery.</summary>
    public RefineryPage Refinery { get; } = new();

    /// <summary>The contract selected on the mobiGlas contracts page.</summary>
    public ContractPage Contract { get; } = new();

    /// <summary>How full the salvage depot is.</summary>
    public DepotPage Salvage { get; } = new();

    /// <summary>Whether this PC can do it.</summary>
    public bool IsSupported => _screen.IsSupported;

    /// <summary>What <paramref name="page"/> is doing.</summary>
    public ScreenWatch StateOf(ScreenPage page)
        => !page.IsOn ? ScreenWatch.Off : _failed ? ScreenWatch.Failed : page.IsOpen ? ScreenWatch.Reading : ScreenWatch.Waiting;

    /// <summary>Turns one on or off. After a failure, turning one off and on tries again for all that are on.</summary>
    public void Set(ScreenPage page, bool on)
    {
        on &= _screen.IsSupported;
        if (on == page.IsOn) return;
        page.Turn(on);
        if (!_pages.Any(p => p.IsOn))
        {
            _running?.Cancel();
            _running = null;
        }
        else if (on && (_running is null || _failed))
        {
            _failed = false;
            var running = _running = new CancellationTokenSource();
            var previous = _loop;
            _loop = Task.Run(() => RunAsync(previous, running.Token), CancellationToken.None);
            _loop.Forget("Screen reading: watch the screen");
        }
    }

    private async Task RunAsync(Task previous, CancellationToken ct)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
        var clock = TimeProvider.System;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                foreach (var page in _pages)
                {
                    if (ct.IsCancellationRequested) return;
                    if (!page.IsOn || page.Due > clock.GetTimestamp()) continue;
                    // The fabricator fills the window. Looking for another screen takes time in which the player's next choice goes unread.
                    if (Fabricator.IsOpen && page != Fabricator) continue;
                    page.Look(_screen);
                    page.Due = clock.GetTimestamp() + (long)(page.Pause.TotalSeconds * clock.TimestampFrequency);
                }
                await Task.Delay(Tick, clock, ct).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
            }
        }
        catch (Exception ex)
        {
            // Every look would fail the same way, so stop instead of filling the log. The cards say so.
            Failures.Report("Screen reading: read the screen", ex);
            if (!ct.IsCancellationRequested) _failed = true;
        }
        finally
        {
            _screen.Dispose();
        }
    }

    /// <summary>Turns all of them off.</summary>
    public void Stop()
    {
        foreach (var page in _pages) Set(page, false);
    }

    /// <inheritdoc />
    public void Dispose() => Stop();
}
