using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrbitOS.App.Services.Reputation;
using OrbitOS.App.Settings;

namespace OrbitOS.App.ViewModels;

/// <summary>The Reputation card: the player's rank with each faction, as last read off the reputation page. Stays on this PC.</summary>
/// <param name="saved">The saved ranks, changed in place.</param>
/// <param name="save">Saves them.</param>
public sealed partial class ScReputationViewModel(Func<List<SavedStanding>> saved, Action save) : ObservableObject
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private List<SavedStanding>? _sample;

    /// <summary>What the reader is doing, or "" while it is off.</summary>
    [ObservableProperty] private string _status = "";
    /// <summary>Why the last choice made on the card did not fully take; empty when it did.</summary>
    [ObservableProperty] private string _problem = "";
    /// <summary>The reader is off and could be turned on.</summary>
    [ObservableProperty] private bool _canTurnOn;
    /// <summary>This PC can read the screen.</summary>
    [ObservableProperty] private bool _isSupported = true;
    /// <summary>The line shown while the card is collapsed.</summary>
    [ObservableProperty] private string _summary = "";
    /// <summary>Nothing has been read yet.</summary>
    [ObservableProperty] private bool _isEmpty = true;

    /// <summary>Every faction read so far, in alphabetical order.</summary>
    public ObservableCollection<ScReputationFaction> Factions { get; } = new();

    /// <summary>Shows the saved ranks, or <paramref name="sample"/> ones.</summary>
    internal void Show(List<SavedStanding>? sample)
    {
        _sample = sample;
        Show();
    }

    /// <summary>Keeps what was read. A ladder that was scrolled away this time keeps its last rank.</summary>
    internal void Note(ReputationReading reading, DateTimeOffset now)
    {
        var list = saved();
        foreach (var s in reading.Standings)
        {
            list.RemoveAll(o => Same(o.Faction, reading.Faction) && Same(o.Section, s.Section));
            list.Add(new SavedStanding
            {
                Faction = reading.Faction, Section = s.Section, Rank = s.Rank, Progress = Math.Round(s.Progress, 2), Next = s.Next,
                RankAt = s.RankAt, NextAt = s.NextAt, ReadAt = now,
            });
        }
        save();
        Show();
    }

    [RelayCommand]
    private void Remove(ScReputationFaction? faction)
    {
        if (faction is null || _sample is not null || saved().RemoveAll(s => Same(s.Faction, faction.Name)) == 0) return;
        save();
        Show();
    }

    private void Show()
    {
        Factions.Clear();
        foreach (var f in (_sample ?? saved()).GroupBy(s => s.Faction, StringComparer.OrdinalIgnoreCase).OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase))
            Factions.Add(new(f.Key, $"Read {f.Max(s => s.ReadAt).ToLocalTime().ToString("d MMM HH:mm", Inv)}",
                f.OrderBy(s => s.Section, StringComparer.OrdinalIgnoreCase).Select(Row).ToList()));
        IsEmpty = Factions.Count == 0;
        Summary = Factions.Count switch { 0 => "", 1 => "1 faction", var n => $"{n} factions" };
    }

    private static ScReputationRow Row(SavedStanding s)
    {
        var percent = Math.Clamp(s.Progress, 0, 1) * 100;
        var next = s.Next is null ? (percent < 100 ? $"{percent.ToString("0", Inv)}%, the highest rank" : "The highest rank") : $"{percent.ToString("0", Inv)}% to {s.Next}";
        if (s is { Next: not null, RankAt: { } from, NextAt: { } to } && to > from)
            next += $" · about {((to - from) * (1 - percent / 100)).ToString("N0", Inv)} points to go";
        return new(s.Section, s.Rank, percent, next);
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>A faction on the Reputation card.</summary>
public sealed record ScReputationFaction(string Name, string ReadAt, IReadOnlyList<ScReputationRow> Standings);

/// <summary>The player's rank on one of its ladders.</summary>
public sealed record ScReputationRow(string Section, string Rank, double Percent, string Next);
