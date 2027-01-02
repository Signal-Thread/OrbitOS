using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrbitOS.App.Services;
using OrbitOS.App.Services.Blueprints;
using OrbitOS.App.Settings;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.ViewModels;

/// <summary>A blueprint found by the search.</summary>
/// <param name="Name">The item it makes.</param>
/// <param name="Detail">What kind of item, and how many missions reward it.</param>
public sealed record ScBlueprintHit(string Name, string Detail);

/// <summary>A contract to run.</summary>
/// <param name="Title">Its title in the game.</param>
/// <param name="Offered">Where it is offered.</param>
/// <param name="Here">It is offered where the player is.</param>
/// <param name="Detail">The standing it needs and how long it takes.</param>
/// <param name="Rewards">Which of the chosen blueprints it can give.</param>
public sealed record ScBlueprintMissionRow(string Title, string Offered, bool Here, string Detail, string Rewards);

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
/// that Game.log says was received is only ticked off here, and where the player is only sorts the contracts.
/// </summary>
public sealed partial class ScBlueprintsViewModel : ObservableObject
{
    /// <summary>How many contracts of each giver are listed until the player asks for all.</summary>
    internal const int ShortList = 3;

    private readonly Func<string, CancellationToken, Task<IReadOnlyList<ScBlueprint>?>> _search;
    private readonly Func<string, CancellationToken, Task<IReadOnlyList<ScBlueprintMission>?>> _missionsFor;
    private readonly OnlineLookups _lookups;
    private readonly LookupScope _searchLookup, _missionLookup;
    private readonly Action<IReadOnlyList<WantedBlueprint>> _save;
    private readonly BlueprintCatalog _catalog;
    private readonly MissionAreas _areas;
    private IReadOnlyList<string> _location = [];
    private readonly HashSet<string> _dismissed = new(StringComparer.OrdinalIgnoreCase);
    private OwnedBlueprints _owned = new([], () => { });
    private bool _syncing;
    private readonly Dictionary<string, IReadOnlyList<ScBlueprintMission>> _missions = new(StringComparer.OrdinalIgnoreCase);
    private bool _loading;

    /// <summary>Creates the card's state.</summary>
    /// <param name="search">Finds blueprints by part of a name; null when the service did not answer.</param>
    /// <param name="missionsFor">The missions that reward a blueprint; null when the service did not answer.</param>
    /// <param name="lookups">Whether the player allows a lookup.</param>
    /// <param name="save">Keeps the choice after the player, or Game.log, changed it.</param>
    /// <param name="catalog">All blueprint names, to add one by hand.</param>
    /// <param name="areas">Where missions are offered.</param>
    public ScBlueprintsViewModel(Func<string, CancellationToken, Task<IReadOnlyList<ScBlueprint>?>> search,
        Func<string, CancellationToken, Task<IReadOnlyList<ScBlueprintMission>?>> missionsFor, OnlineLookups lookups,
        Action<IReadOnlyList<WantedBlueprint>> save, BlueprintCatalog catalog, MissionAreas areas)
    {
        (_search, _missionsFor, _lookups, _save, _catalog, _areas) = (search, missionsFor, lookups, save, catalog, areas);
        (_searchLookup, _missionLookup) = (lookups.Scope(), lookups.Scope());
    }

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

    /// <summary>Contracts to run, by who offers them; those with one where the player is first, then those that cover most of the chosen blueprints.</summary>
    public ObservableCollection<ScBlueprintGiver> Givers { get; } = new();

    /// <summary>One line for the collapsed card.</summary>
    public string Summary => Wanted.Count == 0 ? (_owned.Names.Count is > 0 and var n ? $"{n} owned" : "None chosen")
        : $"{Wanted.Count(w => w.Have)} of {Wanted.Count} received";

    partial void OnShowAllChanged(bool value) => Show();

    /// <summary>The player is here now: list what is offered here first. Sends nothing.</summary>
    /// <param name="location">Outermost first, or empty when not known.</param>
    internal void Follow(IReadOnlyList<string> location)
    {
        if (_location.SequenceEqual(location)) return;
        _location = location;
        Show();
    }

    /// <summary>Show this choice instead of the current one, forgetting searches and any lookup still running.</summary>
    /// <param name="wanted">The chosen blueprints.</param>
    /// <param name="owned">The blueprints the player has.</param>
    internal void Load(IEnumerable<WantedBlueprint> wanted, OwnedBlueprints owned)
    {
        _owned.Changed -= OnOwnedChanged;
        _owned = owned;
        Seen.Clear();
        ReaderNote = "";
        _dismissed.Clear();
        OnPropertyChanged(nameof(HasSeen));
        OwnedQuery = "";
        _missionLookup.Cancel();
        _loading = false;
        CloseSearch();
        _missions.Clear();
        Wanted.Clear();
        foreach (var w in wanted)
        {
            if (w is null || string.IsNullOrWhiteSpace(w.Name) || IsChosen(w.Name)) continue;
            // Ticked by a version that had no list of owned blueprints yet.
            if (w.Have && !_owned.Knows(w.Name)) _owned.Set(w.Name, true, default);
            Wanted.Add(new(w.Name.Trim(), _owned.Has(w.Name), OnHaveChanged));
        }
        _owned.Changed += OnOwnedChanged;
        ShowOwned();
        Show();
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        var text = Query.Trim();
        if (Searching || text.Length == 0) return;
        if (text.Length < 2) { SearchStatus = "Type at least two letters."; return; }
        if (_lookups.Blocked is { } why) { SearchStatus = why; return; }
        using var run = _searchLookup.Begin();
        Searching = true;
        SearchStatus = "Searching…";
        try
        {
            var found = await run.AskAsync(ct => _search(text, ct)).ConfigureAwait(true);
            Hits.Clear();
            foreach (var b in found ?? [])
                if (!IsChosen(b.Name) && !Hits.Any(h => SameName(h.Name, b.Name))) Hits.Add(new(b.Name, Describe(b)));
            SearchStatus = found is null ? "The Star Citizen Wiki did not answer; try again later."
                : found.Count == 0 ? $"No blueprint is called “{text}”."
                : Hits.Count == 0 ? "You already chose every match."
                : found.Count >= ScWikiClient.MaxBlueprints ? $"Only the first {ScWikiClient.MaxBlueprints} matches are shown. Type more of the name to narrow it down."
                : "";
        }
        catch (OperationCanceledException) when (run.Token.IsCancellationRequested)
        {
            if (run.IsLatest) SearchStatus = _lookups.Stopped;
        }
        finally { if (run.IsLatest) Searching = false; }
    }

    /// <summary>Close the search results, or give up on a search that is still running.</summary>
    [RelayCommand]
    private void CloseSearch()
    {
        _searchLookup.Cancel();
        Searching = false;
        Hits.Clear();
        Query = SearchStatus = "";
    }

    [RelayCommand]
    private async Task AddAsync(ScBlueprintHit? hit)
    {
        if (hit is null) return;
        Hits.Remove(hit);
        if (IsChosen(hit.Name)) return;
        Wanted.Add(new(hit.Name, _owned.Has(hit.Name), OnHaveChanged));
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
        if (missing.Count == 0 || _lookups.Blocked is not null) { Show(); return; }
        using var run = _missionLookup.Begin();   // takes over what an earlier one had not loaded yet
        _loading = true;
        Show();
        try
        {
            foreach (var name in missing)
            {
                var missions = await run.AskAsync(ct => _missionsFor(name, ct)).ConfigureAwait(true);
                if (missions is null) break;   // the service is down: don't ask it once for each blueprint
                _missions[name] = missions;
            }
        }
        catch (OperationCanceledException) when (run.Token.IsCancellationRequested) { }   // Show offers to try again
        finally
        {
            if (run.IsLatest)
            {
                _loading = false;
                Show();
            }
        }
    }

    private void OnHaveChanged(ScWantedBlueprint blueprint)
    {
        if (!_syncing) _owned.Set(blueprint.Name, blueprint.Have, Clock());
    }

    /// <summary>The list of owned blueprints changed: tick the chosen ones to match.</summary>
    private void OnOwnedChanged()
    {
        _syncing = true;
        foreach (var w in Wanted) w.Have = _owned.Has(w.Name);
        _syncing = false;
        ReaderNote = "";   // it may be about what just changed
        if (Seen.Where(_owned.Has).ToList() is { Count: > 0 } known)
        {
            foreach (var name in known) Seen.Remove(name);
            OnPropertyChanged(nameof(HasSeen));
        }
        Save();
        ShowOwned();
        Show();
    }

    private void Save() => _save(Wanted.Select(w => new WantedBlueprint { Name = w.Name, Have = w.Have }).ToList());

    private bool IsChosen(string name) => Wanted.Any(w => SameName(w.Name, name));

    private static bool SameName(string a, string b) => OwnedBlueprints.SameName(a, b);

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
        var shown = all.Select(g => ShowAll ? g : g with { Missions = g.Missions.Take(ShortList).ToList() }).ToList();
        // Moving about often changes nothing, and then the list should not be built again under the player's eyes.
        if (!shown.Select(g => g.Giver).SequenceEqual(Givers.Select(g => g.Giver)) || !shown.SelectMany(g => g.Missions).SequenceEqual(Givers.SelectMany(g => g.Missions)))
        {
            Givers.Clear();
            foreach (var g in shown) Givers.Add(g);
        }

        NeedsLoad = notLoaded && !_loading;
        Status = Wanted.Count == 0 ? "Search for a blueprint and add it to see which contracts reward it."
            : _loading ? "Looking up missions…"
            : notLoaded ? _lookups.Blocked ?? "The Star Citizen Wiki did not answer for every blueprint."
            : open.Count == 0 ? "You have every blueprint you chose."
            : Givers.Count == 0 ? "The Wiki knows no released mission for these."
            : "";
    }

    /// <summary>
    /// The contracts by giver, those offered where the player is first. The Wiki lists each variant (area, size) of a
    /// contract apart, but the player sees one title in the game's contract list, so variants share a row. Not when they give
    /// different blueprints, or when only some are offered here: a row must hold for every place it names.
    /// </summary>
    private List<ScBlueprintGiver> Group(IEnumerable<ScBlueprintMission> missions, IReadOnlyList<string> wanted)
    {
        return missions
            .Select(m => (Mission: m, Here: _areas.IsOfferedAt(m, _location),
                Gives: string.Join(", ", wanted.Where(w => m.Blueprints.Contains(w, StringComparer.OrdinalIgnoreCase)))))
            .GroupBy(m => m.Mission.Giver ?? "", StringComparer.OrdinalIgnoreCase)
            .Select(g => (Giver: g.Key.Length > 0 ? g.Key : "Giver not known", Rows: g
                .GroupBy(m => (Title: m.Mission.Title.ToUpperInvariant(), m.Here, m.Gives))
                .Select(t => (t.First().Mission.Title, t.Key.Here, t.Key.Gives, Variants: t.Select(m => m.Mission).ToList(),
                    Count: wanted.Count(w => t.First().Mission.Blueprints.Contains(w, StringComparer.OrdinalIgnoreCase)),
                    // A variant without a known standing says nothing about the others.
                    Easiest: t.Select(m => m.Mission).OrderBy(m => m.MinReputation ?? int.MaxValue).First()))
                .OrderByDescending(r => r.Here).ThenByDescending(r => r.Count).ThenBy(r => r.Easiest.MinReputation ?? int.MaxValue)
                .ThenBy(r => r.Title, StringComparer.OrdinalIgnoreCase)
                .ToList()))
            .OrderByDescending(g => g.Rows[0].Here)
            .ThenByDescending(g => g.Rows.SelectMany(r => r.Variants).SelectMany(m => m.Blueprints).Intersect(wanted, StringComparer.OrdinalIgnoreCase).Count())
            .ThenBy(g => g.Giver, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ScBlueprintGiver(g.Giver, g.Rows.Select(r =>
                new ScBlueprintMissionRow(r.Title, _areas.Describe(r.Variants, r.Here), r.Here, Detail(r.Variants, r.Easiest), "Can give: " + r.Gives)).ToList()))
            .ToList();
    }

    private static string Detail(IReadOnlyList<ScBlueprintMission> variants, ScBlueprintMission easiest)
    {
        var parts = new List<string>();
        if (easiest.MinStanding is { } standing) parts.Add(easiest.MinReputation is > 0 ? $"needs {standing}" : $"open to {standing}");
        var minutes = variants.Select(m => m.Minutes).OfType<double>().Select(m => (int)Math.Max(1, Math.Round(m))).ToList();
        if (minutes.Count > 0)
            parts.Add(minutes.Min() == minutes.Max() ? $"about {minutes.Min()} min" : $"about {minutes.Min()}–{minutes.Max()} min");
        if (variants.All(m => m.Illegal)) parts.Add("illegal");
        return string.Join(" · ", parts);
    }
}
