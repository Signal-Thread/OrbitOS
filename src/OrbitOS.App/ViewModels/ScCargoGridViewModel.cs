using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrbitOS.App.Services;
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
/// The Cargo grid card: a ship's cargo grids filled with boxes. It follows the ship the player flies until they look up
/// another one. A new ship starts filled to the brim, and changing a count loads it again.
/// </summary>
public sealed partial class ScCargoGridViewModel : ObservableObject
{
    private const string NoShip = "Board a ship, or look one up by name.";

    private readonly Func<string, CancellationToken, Task<ScShipSpecs?>> _find;
    private readonly OnlineLookups _lookups;
    private readonly LookupScope _lookup;
    private ScShipSpecs? _shown, _own;
    private string? _ownKey;
    private string _ownStatus = NoShip, _shownStatus = NoShip;
    private bool _manual, _settingCounts;

    /// <summary>Creates the card's state.</summary>
    /// <param name="find">Finds a ship by name; null when there is none or the service did not answer.</param>
    /// <param name="lookups">Whether the player allows a lookup.</param>
    public ScCargoGridViewModel(Func<string, CancellationToken, Task<ScShipSpecs?>> find, OnlineLookups lookups)
    {
        (_find, _lookups, _lookup) = (find, lookups, lookups.Scope());
        Counts = [.. ScCargoLoader.Sizes.Select(s => new ScCargoCount(s, Reload))];
    }

    /// <summary>The ship to look up, as typed; blank for the player's own.</summary>
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private string _status = NoShip;
    /// <summary>The ship shown, or "".</summary>
    [ObservableProperty] private string _ship = "";
    /// <summary>Boxes in their places, for the drawing; null without a ship that has a grid.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(Capacity), nameof(Percent), nameof(Summary))] private ScCargoLoad? _load;
    /// <summary>What was asked for but found no place, or "".</summary>
    [ObservableProperty] private string _leftOver = "";

    /// <summary>One count per box size, smallest first.</summary>
    public IReadOnlyList<ScCargoCount> Counts { get; }

    /// <summary>"46 / 46 SCU".</summary>
    public string Capacity => Load is { } l ? $"{Number(l.Loaded)} / {(_shown is { CargoGridsAgree: false } ? "≈ " : "")}{Number(l.Capacity)} SCU" : "";

    /// <summary>How full the grids are, 0 to 100.</summary>
    public double Percent => Load is { Capacity: > 0 } l ? 100.0 * l.Loaded / l.Capacity : 0;

    /// <summary>One line for the collapsed card.</summary>
    public string Summary => Load is null ? "No ship" : $"{Ship} {Capacity}";

    /// <summary>A name being typed is not the one that was asked for: drop a lookup still running.</summary>
    partial void OnQueryChanged(string value)
    {
        _lookup.Cancel();
        Status = _shownStatus;
    }

    /// <summary>
    /// The player boarded the ship with this class name, or (null) left one. The last ship stays after leaving it, since
    /// that is when it gets loaded, but another ship's grid never does.
    /// </summary>
    internal void OwnShipChanged(string? key)
    {
        if (key is null) _ownStatus = _own is null ? NoShip : "The ship you flew last.";
        else if (key == _ownKey && _own is not null) _ownStatus = "";
        else (_ownKey, _own, _ownStatus) = (key, null, _lookups.Blocked ?? "Looking up your ship…");
        if (!_manual) Show(_own, _ownStatus);
    }

    /// <summary>The lookup of the player's own ship is done; null: nothing was found.</summary>
    internal void OwnShipFound(ScShipSpecs? ship)
    {
        var blocked = _lookups.Blocked;   // lookups may have been turned off meanwhile
        _own = blocked is null ? ship : null;
        _ownStatus = blocked ?? (ship is null ? "Your ship was not found (or the Star Citizen Wiki is unreachable)." : "");
        if (!_manual) Show(_own, _ownStatus);
    }

    /// <summary>The player turned online lookups off: what they found goes too.</summary>
    internal void LookupsOff(string why)
    {
        Reset();
        _ownStatus = why;
        Show(null, why);
    }

    /// <summary>Forget everything (sample data was switched on or off).</summary>
    internal void Reset()
    {
        (_own, _ownKey, _ownStatus, _manual) = (null, null, NoShip, false);
        Query = "";
        Show(null, NoShip);
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task FindAsync()
    {
        var name = Query.Trim();
        _lookup.Cancel();
        if (name.Length == 0)
        {
            _manual = false;
            Show(_own, _ownStatus);
            return;
        }
        if (_lookups.Blocked is { } why) { Status = why; return; }
        Status = "Looking up " + name + "…";
        using var run = _lookup.Begin();
        ScShipSpecs? ship;
        try { ship = await run.AskAsync(ct => _find(name, ct)).ConfigureAwait(true); }
        catch (OperationCanceledException) when (run.Token.IsCancellationRequested)
        {
            // Not the latest: the name was changed, or another ship was asked for, meanwhile.
            if (run.IsLatest) Status = _lookups.Stopped;
            return;
        }
        if (ship is null) { Status = $"No ship called “{name}” found (or the Star Citizen Wiki is unreachable)."; return; }
        _manual = true;
        Show(ship, "");
    }

    /// <summary>Load the largest boxes that fit, then smaller ones until the ship is full.</summary>
    [RelayCommand]
    private void Fill()
    {
        if (CanLoad) SetCounts(ScCargoLoader.Fill(_shown!.CargoGrids).Count);
    }

    /// <summary>Take every box out.</summary>
    [RelayCommand]
    private void Clear() => SetCounts(_ => 0);

    private bool CanLoad => _shown is { CargoGrids.Count: > 0 } s && ScCargoLoader.CanLoad(s.CargoGrids);

    private void Show(ScShipSpecs? ship, string status)
    {
        var same = ReferenceEquals(ship, _shown);
        _shown = ship;
        Ship = ship?.Name ?? "";
        Status = _shownStatus = ship switch
        {
            null => status,
            { CargoGrids.Count: 0 } => $"The Wiki lists no cargo grid for the {ship.Name}.",
            _ when !CanLoad => $"The cargo grid the Wiki lists for the {ship.Name} is too large to be right, so it isn't loaded.",
            { CargoGridsAgree: false } => $"The Wiki's grid sizes don't match the capacity it lists for the {ship.Name}"
                + (ship.CargoScu is { } scu ? $" ({Number(scu)} SCU)" : "") + ", so this is a rough estimate.",
            _ => status,
        };
        if (same) return;   // keep the counts the player changed
        SetCounts(CanLoad ? ScCargoLoader.Fill(ship!.CargoGrids).Count : _ => 0);
    }

    private void SetCounts(Func<int, int> count)
    {
        _settingCounts = true;
        foreach (var c in Counts) c.Text = count(c.Scu).ToString(CultureInfo.InvariantCulture);
        _settingCounts = false;
        Reload();
    }

    private void Reload()
    {
        if (_settingCounts) return;
        Load = CanLoad ? ScCargoLoader.Load(_shown!.CargoGrids, scu => Counts.First(c => c.Scu == scu).Value) : null;
        var missing = Load is null ? [] : Counts.Where(c => c.Value > Load.Count(c.Scu)).Select(c => $"{c.Value - Load.Count(c.Scu)} × {c.Label}").ToList();
        LeftOver = missing.Count == 0 ? "" : "No room found for " + string.Join(", ", missing);
    }

    private static string Number(double value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
