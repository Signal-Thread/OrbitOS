using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using OrbitOS.App.Services;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.ViewModels;

/// <summary>
/// The Ship specs card: what the Star Citizen Wiki knows about the ship being flown. The lookup sends only the ship's
/// class name, and only while online lookups are on. Turning them on looks up the ship the player is already in;
/// turning them off clears what was found.
/// </summary>
public sealed partial class ScShipSpecsViewModel : ObservableObject
{
    private const string NoShip = "Board a ship to see its specs.";

    private readonly Func<string, CancellationToken, Task<ScShipSpecs?>> _find;
    private readonly OnlineLookups _lookups;
    private readonly LookupScope _lookup;
    private (string? Ship, bool Sample, string? Blocked)? _shownFor;

    /// <summary>Creates the card's state.</summary>
    /// <param name="find">Finds a ship by class name; null when there is none or the service did not answer.</param>
    /// <param name="lookups">Whether the player allows lookups.</param>
    public ScShipSpecsViewModel(Func<string, CancellationToken, Task<ScShipSpecs?>> find, OnlineLookups lookups)
        => (_find, _lookups, _lookup) = (find, lookups, lookups.Scope());

    /// <summary>What the card is about, or why it is empty.</summary>
    [ObservableProperty] private string _status = NoShip;

    /// <summary>"Label: value" lines from the Wiki.</summary>
    public ObservableCollection<string> Lines { get; } = [];

    /// <summary>The class name of the ship the card is about, or null.</summary>
    public string? Ship => _shownFor?.Ship;

    /// <summary>What was found for <see cref="Ship"/>, or null.</summary>
    public ScShipSpecs? Specs { get; private set; }

    /// <summary>Raised when the ship, or the permission to look it up, changed; nothing is known about it yet.</summary>
    public event Action? Changed;

    /// <summary>Raised when the lookup of the ship is done.</summary>
    public event Action? Found;

    /// <summary>Every dashboard tick: the ship the player is in now.</summary>
    /// <param name="ship">Its class name, or null.</param>
    /// <param name="sample">Developer mode: nothing is looked up.</param>
    internal Task FollowAsync(string? ship, bool sample)
    {
        var now = (ship, sample, sample ? null : _lookups.Blocked);
        if (_shownFor == now) return Task.CompletedTask;
        Clear();
        _shownFor = now;
        Changed?.Invoke();
        if (ship is null) return Task.CompletedTask;
        if ((sample ? "Developer mode: no lookups." : now.Item3) is not { } why) return LookUpAsync(ship);
        Status = why;
        return Task.CompletedTask;
    }

    /// <summary>Forgets the ship and abandons its lookup; the next tick starts over.</summary>
    internal void Clear()
    {
        _lookup.Cancel();
        _shownFor = null;
        Specs = null;
        Lines.Clear();
        Status = NoShip;
    }

    private async Task LookUpAsync(string ship)
    {
        using var run = _lookup.Begin();
        Status = "Looking up " + ship + "…";
        ScShipSpecs? specs;
        try { specs = await run.AskAsync(ct => _find(ship, ct)).ConfigureAwait(true); }
        catch (OperationCanceledException) when (run.Token.IsCancellationRequested)
        {
            if (!run.IsLatest) return;
            Clear();   // so that it is asked for again once that is allowed
            Status = _lookups.Stopped;
            return;
        }
        Specs = specs;
        if (specs is null) Status = "No specs found for " + ship + " (or the Wiki is unreachable).";
        else
        {
            Status = $"{specs.Manufacturer} {specs.Name}".Trim() + (specs.GameVersion is { } gv ? $" · data for {gv}" : "");
            foreach (var line in Describe(specs)) Lines.Add(line);
        }
        Found?.Invoke();
    }

    private static IEnumerable<string> Describe(ScShipSpecs s)
    {
        static string? N(double? d, string unit = "") => d is { } x ? x.ToString("N0", CultureInfo.InvariantCulture) + unit : null;
        (string Label, string? Value)[] lines =
        [
            ("Role", s.Role ?? s.Focus ?? s.Career),
            ("Size", s.Size),
            ("Crew", s.CrewMin is { } min ? s.CrewMax is { } max && max != min ? $"{min}–{max}" : $"{min}" : null),
            ("Cargo", N(s.CargoScu, " SCU")),
            ("SCM / max", s.ScmSpeed is not null || s.MaxSpeed is not null ? $"{N(s.ScmSpeed) ?? "?"} / {N(s.MaxSpeed) ?? "?"} m/s" : null),
            ("Shields", N(s.ShieldHp, " HP")),
            ("Hull", N(s.HullHp, " HP")),
            ("Hydrogen", N(s.HydrogenFuelCapacity)),
            ("Quantum fuel", N(s.QuantumFuelCapacity)),
            ("In-game price", N(s.PriceAuec, " aUEC")),
        ];
        return lines.Where(l => !string.IsNullOrWhiteSpace(l.Value)).Select(l => $"{l.Label}: {l.Value}");
    }
}
