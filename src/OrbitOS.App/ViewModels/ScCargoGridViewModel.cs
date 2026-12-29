using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.ViewModels;

/// <summary>How many boxes of one size to load, as typed.</summary>
public sealed partial class ScCargoCount(int scu, Action changed) : ObservableObject
{
    /// <summary>The size in SCU.</summary>
    public int Scu { get; } = scu;

    /// <summary>"16 SCU".</summary>
    public string Label { get; } = $"{scu} SCU";

    [ObservableProperty] private string _text = "0";

    /// <summary>The number typed; 0 when it isn't one.</summary>
    public int Value => int.TryParse(Text, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;

    partial void OnTextChanged(string value) => changed();
}

/// <summary>
/// The Cargo grid card: a ship's cargo grids filled with boxes. It shows the ship the player flies until they look up
/// another one. A new ship starts filled to the brim, and changing a count loads it again.
/// </summary>
public sealed partial class ScCargoGridViewModel : ObservableObject
{
    private readonly Func<string, Task<ScShipSpecs?>> _find;
    private readonly Func<string?> _blocked;
    private IReadOnlyList<ScCargoGrid> _grids = [];
    private ScShipSpecs? _own;
    private bool _filling;
    private int _lookup;

    /// <summary>Creates the card's state.</summary>
    /// <param name="find">Finds a ship by name; null when there is none or the service did not answer.</param>
    /// <param name="blocked">Why a lookup is not allowed right now, or null.</param>
    public ScCargoGridViewModel(Func<string, Task<ScShipSpecs?>> find, Func<string?> blocked)
    {
        (_find, _blocked) = (find, blocked);
        Counts = [.. ScCargoLoader.Sizes.Select(s => new ScCargoCount(s, Reload))];
    }

    /// <summary>The ship to look up, as typed; blank for the player's own.</summary>
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private string _status = "Board a ship, or look one up by name.";
    /// <summary>The ship shown, or "".</summary>
    [ObservableProperty] private string _ship = "";
    /// <summary>Boxes in their places, for the drawing; null without a ship that has a grid.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Capacity), nameof(Percent), nameof(Summary))] private ScCargoLoad? _load;
    /// <summary>What was asked for but found no place, or "".</summary>
    [ObservableProperty] private string _leftOver = "";

    /// <summary>One count per box size, smallest first.</summary>
    public IReadOnlyList<ScCargoCount> Counts { get; }

    /// <summary>"46 / 46 SCU".</summary>
    public string Capacity => Load is { } l ? $"{l.Loaded.ToString("N0", CultureInfo.InvariantCulture)} / {l.Capacity.ToString("N0", CultureInfo.InvariantCulture)} SCU" : "";

    /// <summary>How full the grids are, 0 to 100.</summary>
    public double Percent => Load is { Capacity: > 0 } l ? 100.0 * l.Loaded / l.Capacity : 0;

    /// <summary>One line for the collapsed card.</summary>
    public string Summary => Load is null ? "No ship" : $"{Ship} {Capacity}";

    /// <summary>The player's own ship's specs arrived.</summary>
    internal void UseOwnShip(ScShipSpecs ship)
    {
        _own = ship;
        if (Query.Trim().Length == 0) Show(ship);
    }

    /// <summary>Forget everything (sample data was switched on or off).</summary>
    internal void Reset()
    {
        _lookup++;
        _own = null;
        _grids = [];
        Query = Ship = LeftOver = "";
        Load = null;
        Status = "Board a ship, or look one up by name.";
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task FindAsync()
    {
        var name = Query.Trim();
        var lookup = ++_lookup;
        if (name.Length == 0)
        {
            if (_own is not null) Show(_own);
            return;
        }
        if (_blocked() is { } why) { Status = why; return; }
        Status = "Looking up " + name + "…";
        var ship = await _find(name).ConfigureAwait(true);
        if (lookup != _lookup) return;   // another ship was asked for meanwhile
        if (ship is null) Status = $"No ship called “{name}” found (or the Star Citizen Wiki is unreachable).";
        else Show(ship);
    }

    /// <summary>Load the largest boxes that fit, then smaller ones until the ship is full.</summary>
    [RelayCommand]
    private void Fill() => SetCounts(ScCargoLoader.Fill(_grids).Count);

    /// <summary>Take every box out.</summary>
    [RelayCommand]
    private void Clear() => SetCounts(_ => 0);

    private void Show(ScShipSpecs ship)
    {
        _lookup++;
        Ship = ship.Name;
        _grids = ship.CargoGrids;
        Status = _grids.Count == 0 ? $"The Wiki lists no cargo grid for the {ship.Name}." : "";
        Fill();
    }

    private void SetCounts(Func<int, int> count)
    {
        _filling = true;
        foreach (var c in Counts) c.Text = count(c.Scu).ToString(CultureInfo.InvariantCulture);
        _filling = false;
        Reload();
    }

    private void Reload()
    {
        if (_filling) return;
        Load = _grids.Count == 0 ? null : ScCargoLoader.Load(_grids, scu => Counts.First(c => c.Scu == scu).Value);
        var missing = Load is null ? [] : Counts.Where(c => c.Value > Load.Count(c.Scu)).Select(c => $"{c.Value - Load.Count(c.Scu)} × {c.Label}").ToList();
        LeftOver = missing.Count == 0 ? "" : "No room found for " + string.Join(", ", missing);
    }
}
