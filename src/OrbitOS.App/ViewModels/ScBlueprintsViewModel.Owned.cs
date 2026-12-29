using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace OrbitOS.App.ViewModels;

// The Owned part of the Blueprints card, and what the fabricator reader saw. All of it stays on this PC.
public sealed partial class ScBlueprintsViewModel
{
    /// <summary>How many blueprints the player does not have yet are offered while they type.</summary>
    internal const int MaxOffers = 8;

    /// <summary>The time, for tests.</summary>
    internal Func<DateTimeOffset> Clock { get; init; } = () => DateTimeOffset.UtcNow;

    /// <summary>Filters the owned blueprints, and finds others to add. Never sent.</summary>
    [ObservableProperty] private string _ownedQuery = "";
    [ObservableProperty] private bool _isOwnedOpen;
    [ObservableProperty] private string _ownedTitle = "";
    /// <summary>What the fabricator reader is doing, or "" while it is off.</summary>
    [ObservableProperty] private string _readerStatus = "";
    /// <summary>Why the last choice made on the card did not fully take; empty when it did.</summary>
    [ObservableProperty] private string _readerProblem = "";
    /// <summary>The reader is off and could be turned on.</summary>
    [ObservableProperty] private bool _canTurnOnReader;

    /// <summary>The blueprints the player has that match <see cref="OwnedQuery"/>.</summary>
    public ObservableCollection<string> Owned { get; } = new();

    /// <summary>Blueprints that match <see cref="OwnedQuery"/> and are not on the list.</summary>
    public ObservableCollection<string> Offers { get; } = new();

    /// <summary>Selected at the fabricator, not on the list, and waiting for the player's answer.</summary>
    public ObservableCollection<string> Seen { get; } = new();

    /// <summary>There is something to answer.</summary>
    public bool HasSeen => Seen.Count > 0;

    partial void OnOwnedQueryChanged(string value) => ShowOwned();

    /// <summary>The fabricator reader saw this blueprint selected: ask about it, unless it is known or already answered.</summary>
    internal void NoteSeen(string blueprint)
    {
        if (_owned.Has(blueprint) || _dismissed.Contains(blueprint) || Seen.Contains(blueprint)) return;
        Seen.Add(blueprint);
        OnPropertyChanged(nameof(HasSeen));
    }

    /// <summary>Forget what was seen but not answered: the reader was turned off.</summary>
    internal void ClearSeen()
    {
        Seen.Clear();
        OnPropertyChanged(nameof(HasSeen));
    }

    [RelayCommand]
    private void AddOwned(string? blueprint)
    {
        if (blueprint is not null) _owned.Set(blueprint, true, Clock());
    }

    [RelayCommand]
    private void RemoveOwned(string? blueprint)
    {
        if (blueprint is not null) _owned.Set(blueprint, false, Clock());
    }

    [RelayCommand]
    private void AddAllSeen()
    {
        foreach (var name in Seen.ToList()) _owned.Set(name, true, Clock());
    }

    /// <summary>The player doesn't have it: don't ask again until OrbitOS restarts.</summary>
    [RelayCommand]
    private void DismissSeen(string? blueprint)
    {
        if (blueprint is null || !Seen.Remove(blueprint)) return;
        _dismissed.Add(blueprint);
        OnPropertyChanged(nameof(HasSeen));
    }

    private void ShowOwned()
    {
        var query = OwnedQuery.Trim();
        bool Matches(string name) => name.Contains(query, StringComparison.OrdinalIgnoreCase);
        var names = _owned.Names;
        OwnedTitle = $"OWNED ({names.Count})";
        Owned.Clear();
        foreach (var name in names.Where(Matches)) Owned.Add(name);
        Offers.Clear();
        if (query.Length >= 2)
            foreach (var name in _catalog.Names.Where(n => Matches(n) && !_owned.Has(n)).Take(MaxOffers)) Offers.Add(name);
    }
}
