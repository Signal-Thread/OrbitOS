using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrbitOS.App.Settings;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.ViewModels;

/// <summary>A blueprint found by the search.</summary>
/// <param name="Name">The item it makes.</param>
/// <param name="Detail">What kind of item, and how many missions reward it.</param>
public sealed record ScBlueprintHit(string Name, string Detail);

/// <summary>A contract to run.</summary>
/// <param name="Title">Its title in the game.</param>
/// <param name="Detail">Star systems, the standing it needs and how long it takes.</param>
/// <param name="Rewards">Which of the chosen blueprints it can give.</param>
public sealed record ScBlueprintMissionRow(string Title, string Detail, string Rewards);

/// <summary>Everything one giver offers for the chosen blueprints.</summary>
public sealed record ScBlueprintGiver(string Giver, IReadOnlyList<ScBlueprintMissionRow> Missions);

/// <summary>A chosen blueprint on the card.</summary>
public sealed partial class ScWantedBlueprint(string name, bool have, Action<ScWantedBlueprint> changed) : ObservableObject
{
    /// <summary>The item it makes.</summary>
    public string Name { get; } = name;

    /// <summary>The player has it, so its missions are left out.</summary>
    [ObservableProperty] private bool _have = have;

    /// <summary>Why there is no mission for it, or "".</summary>
    [ObservableProperty] private string _note = "";

    partial void OnHaveChanged(bool value) => changed(this);
}

/// <summary>
/// The Blueprints card: search for blueprints, choose some, and see which contracts reward them and who offers those.
/// What the player searches for and chooses is sent to the Star Citizen Wiki; what the game reports never is. A blueprint
/// that Game.log says was received is only ticked off here.
/// </summary>
public sealed partial class ScBlueprintsViewModel : ObservableObject
{
    /// <summary>How many contracts of each giver are listed until the player asks for all.</summary>
    internal const int ShortList = 3;

    private readonly Func<string, Task<IReadOnlyList<ScBlueprint>?>> _search;
    private readonly Func<string, Task<IReadOnlyList<ScBlueprintMission>?>> _missionsFor;
    private readonly Func<string?> _blocked;
    private readonly Action<IReadOnlyList<WantedBlueprint>> _save;
    private readonly Func<string, bool> _received;
    private readonly Dictionary<string, IReadOnlyList<ScBlueprintMission>> _missions = new(StringComparer.OrdinalIgnoreCase);
    private int _generation, _loading;

    /// <summary>Creates the card's state.</summary>
    /// <param name="search">Finds blueprints by part of a name; null when the service did not answer.</param>
    /// <param name="missionsFor">The missions that reward a blueprint; null when the service did not answer.</param>
    /// <param name="blocked">Why a lookup is not allowed right now, or null.</param>
    /// <param name="save">Keeps the choice after the player, or Game.log, changed it.</param>
    /// <param name="received">Whether Game.log already reported this blueprint this session.</param>
    public ScBlueprintsViewModel(Func<string, Task<IReadOnlyList<ScBlueprint>?>> search,
        Func<string, Task<IReadOnlyList<ScBlueprintMission>?>> missionsFor, Func<string?> blocked,
        Action<IReadOnlyList<WantedBlueprint>> save, Func<string, bool> received)
        => (_search, _missionsFor, _blocked, _save, _received) = (search, missionsFor, blocked, save, received);

    /// <summary>What to search for, as typed.</summary>
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private string _searchStatus = "";
    [ObservableProperty] private bool _searching;
    [ObservableProperty] private string _status = "";
    /// <summary>Some chosen blueprint's missions are not loaded, and nothing is loading them.</summary>
    [ObservableProperty] private bool _needsLoad;
    /// <summary>List every contract instead of the first few of each giver.</summary>
    [ObservableProperty] private bool _showAll;
    /// <summary>There are more contracts than the short list shows.</summary>
    [ObservableProperty] private bool _hasMore;

    /// <summary>Search results that are not chosen yet.</summary>
    public ObservableCollection<ScBlueprintHit> Hits { get; } = new();

    /// <summary>The chosen blueprints.</summary>
    public ObservableCollection<ScWantedBlueprint> Wanted { get; } = new();

    /// <summary>Contracts to run, by who offers them; the giver that covers most of the chosen blueprints first.</summary>
    public ObservableCollection<ScBlueprintGiver> Givers { get; } = new();

    /// <summary>One line for the collapsed card.</summary>
    public string Summary => Wanted.Count == 0 ? "None chosen" : $"{Wanted.Count(w => w.Have)} of {Wanted.Count} received";

    partial void OnShowAllChanged(bool value) => Show();

    /// <summary>Show this choice instead of the current one, forgetting searches and any lookup still running.</summary>
    internal void Load(IEnumerable<WantedBlueprint> wanted)
    {
        _generation++;
        _loading = 0;
        Searching = false;
        Query = SearchStatus = "";
        Hits.Clear();
        _missions.Clear();
        Wanted.Clear();
        foreach (var w in wanted)
            if (w is not null && !string.IsNullOrWhiteSpace(w.Name) && !IsChosen(w.Name)) Wanted.Add(new(w.Name.Trim(), w.Have, OnHaveChanged));
        Show();
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        var text = Query.Trim();
        if (Searching || text.Length == 0) return;
        if (text.Length < 2) { SearchStatus = "Type at least two letters."; return; }
        if (_blocked() is { } why) { SearchStatus = why; return; }
        var generation = _generation;
        Searching = true;
        SearchStatus = "Searching…";
        try
        {
            var found = await _search(text).ConfigureAwait(true);
            if (generation != _generation) return;
            Hits.Clear();
            foreach (var b in found ?? [])
                if (!IsChosen(b.Name) && !Hits.Any(h => SameName(h.Name, b.Name))) Hits.Add(new(b.Name, Describe(b)));
            SearchStatus = found is null ? "The Star Citizen Wiki did not answer; try again later."
                : found.Count == 0 ? $"No blueprint is called “{text}”."
                : Hits.Count == 0 ? "You already chose every match."
                : found.Count >= ScWikiClient.MaxBlueprints ? $"Only the first {ScWikiClient.MaxBlueprints} matches are shown. Type more of the name to narrow it down."
                : "";
        }
        finally { if (generation == _generation) Searching = false; }
    }

    /// <summary>Close the search results.</summary>
    [RelayCommand]
    private void CloseSearch()
    {
        Hits.Clear();
        Query = SearchStatus = "";
    }

    [RelayCommand]
    private async Task AddAsync(ScBlueprintHit? hit)
    {
        if (hit is null) return;
        Hits.Remove(hit);
        if (IsChosen(hit.Name)) return;
        Wanted.Add(new(hit.Name, _received(Key(hit.Name)), OnHaveChanged));
        Save();
        await LoadMissionsAsync().ConfigureAwait(true);
    }

    [RelayCommand]
    private void Remove(ScWantedBlueprint? blueprint)
    {
        if (blueprint is null || !Wanted.Remove(blueprint)) return;
        Save();
        Show();
    }

    /// <summary>
    /// Look up the missions of every chosen blueprint that has none loaded yet. Received ones too: what the game reports
    /// must not decide what is sent.
    /// </summary>
    [RelayCommand]
    internal async Task LoadMissionsAsync()
    {
        var missing = Wanted.Select(w => w.Name).Where(n => !_missions.ContainsKey(n)).ToList();
        if (missing.Count == 0 || _blocked() is not null) { Show(); return; }
        var generation = _generation;
        _loading++;
        Show();
        try
        {
            foreach (var name in missing)
            {
                var missions = await _missionsFor(name).ConfigureAwait(true);
                if (generation != _generation) return;
                if (missions is null) break;   // the service is down: don't ask it once for each blueprint
                _missions[name] = missions;
            }
        }
        finally
        {
            if (generation == _generation)
            {
                _loading--;
                Show();
            }
        }
    }

    /// <summary>Game.log reported a received blueprint: tick it off when it is a chosen one.</summary>
    internal void NoteReceived(string blueprint)
    {
        if (Wanted.FirstOrDefault(w => SameName(w.Name, blueprint)) is { } wanted) wanted.Have = true;
    }

    private void OnHaveChanged(ScWantedBlueprint blueprint)
    {
        Save();
        Show();
    }

    private void Save() => _save(Wanted.Select(w => new WantedBlueprint { Name = w.Name, Have = w.Have }).ToList());

    private bool IsChosen(string name) => Wanted.Any(w => SameName(w.Name, name));

    internal static bool SameName(string a, string b) => string.Equals(Key(a), Key(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>A name for comparing: the game and the Wiki may differ in quote style and spacing.</summary>
    private static string Key(string name)
        => string.Join(' ', name.Replace('“', '"').Replace('”', '"').Replace('’', '\'').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Describe(ScBlueprint b)
        => string.Join(" · ", new[]
        {
            b.Type,
            b.IsDefault ? "everyone has it" : b.MissionCount switch { 0 => "no known mission", 1 => "1 mission", var n => $"{n} missions" },
        }.Where(s => !string.IsNullOrEmpty(s)));

    private void Show()
    {
        OnPropertyChanged(nameof(Summary));
        foreach (var w in Wanted) w.Note = _missions.TryGetValue(w.Name, out var known) && known.Count == 0 ? "The Wiki knows no released mission for it." : "";

        var open = Wanted.Where(w => !w.Have).Select(w => w.Name).ToList();
        var notLoaded = Wanted.Any(w => !_missions.ContainsKey(w.Name));
        var all = Group(open.SelectMany(n => _missions.GetValueOrDefault(n) ?? []), open);
        HasMore = all.Any(g => g.Missions.Count > ShortList);
        Givers.Clear();
        foreach (var g in all) Givers.Add(ShowAll ? g : g with { Missions = g.Missions.Take(ShortList).ToList() });

        NeedsLoad = notLoaded && _loading == 0;
        Status = Wanted.Count == 0 ? "Search for a blueprint and add it to see which contracts reward it."
            : _loading > 0 ? "Looking up missions…"
            : notLoaded ? _blocked() ?? "The Star Citizen Wiki did not answer for every blueprint."
            : open.Count == 0 ? "You have every blueprint you chose."
            : Givers.Count == 0 ? "The Wiki knows no released mission for these."
            : "";
    }

    /// <summary>
    /// The contracts by giver. Contracts with the same title and giver are one row: the Wiki lists each variant (star
    /// system, size) apart, but the player sees one title in the game's contract list.
    /// </summary>
    internal static List<ScBlueprintGiver> Group(IEnumerable<ScBlueprintMission> missions, IReadOnlyList<string> wanted)
    {
        return missions
            .GroupBy(m => m.Giver ?? "", StringComparer.OrdinalIgnoreCase)
            .Select(g => (Giver: g.Key.Length > 0 ? g.Key : "Giver not known", Rows: g
                .GroupBy(m => m.Title, StringComparer.OrdinalIgnoreCase)
                .Select(t => (Title: t.Key, Variants: t.ToList(),
                    Gives: wanted.Where(w => t.Any(m => m.Blueprints.Contains(w, StringComparer.OrdinalIgnoreCase))).ToList(),
                    // A variant without a known standing says nothing about the others.
                    Easiest: t.OrderBy(m => m.MinReputation ?? int.MaxValue).First()))
                .OrderByDescending(r => r.Gives.Count).ThenBy(r => r.Easiest.MinReputation ?? int.MaxValue).ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
                .ToList()))
            .OrderByDescending(g => g.Rows.SelectMany(r => r.Gives).Distinct(StringComparer.OrdinalIgnoreCase).Count())
            .ThenBy(g => g.Giver, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ScBlueprintGiver(g.Giver, g.Rows.Select(r =>
                new ScBlueprintMissionRow(r.Title, Detail(r.Variants, r.Easiest), "Can give: " + string.Join(", ", r.Gives))).ToList()))
            .ToList();
    }

    private static string Detail(IReadOnlyList<ScBlueprintMission> variants, ScBlueprintMission easiest)
    {
        var parts = new List<string>();
        var systems = variants.SelectMany(m => m.StarSystems).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();
        if (systems.Count > 0) parts.Add(string.Join(", ", systems));
        if (easiest.MinStanding is { } standing) parts.Add(easiest.MinReputation is > 0 ? $"needs {standing}" : $"open to {standing}");
        var minutes = variants.Select(m => m.Minutes).OfType<double>().Select(m => (int)Math.Max(1, Math.Round(m))).ToList();
        if (minutes.Count > 0)
            parts.Add(minutes.Min() == minutes.Max() ? $"about {minutes.Min()} min" : $"about {minutes.Min()}–{minutes.Max()} min");
        if (variants.All(m => m.Illegal)) parts.Add("illegal");
        return string.Join(" · ", parts);
    }
}
