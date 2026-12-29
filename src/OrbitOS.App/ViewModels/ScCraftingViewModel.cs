using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using StarCitizen.Community.Crafting;
using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.ViewModels;

/// <summary>A blueprint found by the search on the Crafting card.</summary>
/// <param name="Id">The Wiki's id for it.</param>
/// <param name="Name">The item it makes.</param>
/// <param name="Mark">"(Owned)" or "(Not Owned)".</param>
/// <param name="Detail">What kind of item it is, or "".</param>
public sealed record ScCraftHit(string Id, string Name, string Mark, string Detail);

/// <summary>A material the blueprint needs.</summary>
/// <param name="Name">"Agricium".</param>
/// <param name="Amount">How much, for all the items to make: "36 cSCU".</param>
/// <param name="Price">What that costs, or "?" when nobody lists it.</param>
/// <param name="Detail">Where the price is from.</param>
/// <param name="Stock">Where the player last bought some, or "".</param>
public sealed record ScCraftMaterialRow(string Name, string Amount, string Price, string Detail, string Stock);

/// <summary>A material to gather at a stop.</summary>
public sealed record ScCraftFind(string Name, string Amount, string Detail);

/// <summary>A place to mine at.</summary>
public sealed record ScCraftStop(string Title, IReadOnlyList<ScCraftFind> Finds);

/// <summary>What players ask for the finished item in one quality.</summary>
public sealed record ScCraftAsk(string Quality, string Price, string Detail);

/// <summary>A choice of what the materials are priced at: the terminals, or players for one quality tier.</summary>
public sealed record ScCraftPricing(int? Tier, string Label);

/// <summary>A star system to mine in.</summary>
public sealed partial class ScCraftSystem(string name) : ObservableObject
{
    /// <summary>"Stanton".</summary>
    public string Name { get; } = name;

    /// <summary>The name with how many of the materials it has: "Stanton (2 of 3)".</summary>
    [ObservableProperty] private string _label = name;
}

/// <summary>What the Crafting card looks up. A null answer means the service could not be reached.</summary>
public sealed record ScCraftingLookups(
    Func<string, CancellationToken, Task<IReadOnlyList<ScBlueprint>?>> Search,
    Func<string, CancellationToken, Task<ScRecipe?>> Recipe,
    Func<string, CancellationToken, Task<ScMaterialSource?>> Source,
    Func<Guid, CancellationToken, Task<IReadOnlyList<ScShopOffer>?>> ShopOffers,
    Func<CancellationToken, Task<IReadOnlyList<UexCommodityPrice>>> TerminalPrices,
    Func<CancellationToken, Task<IReadOnlyList<UexMarketPrice>>> MarketPrices);

/// <summary>
/// The Crafting card: pick a blueprint and see what it needs, what that costs, what the item sells for and where to mine
/// the materials, in the star system the player is in or picks. Only the blueprint and its materials are looked up; where
/// the player is and what they bought is matched here and never sent.
/// </summary>
public sealed partial class ScCraftingViewModel : ObservableObject
{
    private const string Marketplace = "https://uexcorp.space/marketplace/";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly ScCraftingLookups _services;
    private readonly OnlineLookups _lookups;
    private readonly LookupScope _search, _details;
    private readonly Action<CraftingChoice> _save;
    private readonly Func<Guid, string?> _lastBought;
    private readonly Func<string, bool> _owned;
    private readonly Action<string, string> _open;

    private IReadOnlyList<ScBlueprint> _found = [];
    private CraftingChoice _choice = new();
    private ScRecipe? _recipe;
    private Dictionary<string, ScMaterialSource?> _sources = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<UexCommodityPrice> _terminalPrices = [];
    private IReadOnlyList<UexMarketPrice> _market = [];
    private IReadOnlyList<ScShopOffer>? _offers = [];
    private bool _systemPicked, _following;
    private string? _playerSystem;

    /// <summary>Creates the card's state.</summary>
    /// <param name="services">The online services, or sample data.</param>
    /// <param name="lookups">Whether the player allows a lookup.</param>
    /// <param name="save">Keeps the blueprint and amount.</param>
    /// <param name="lastBought">Where the player last bought a material, by its game id, or null.</param>
    /// <param name="owned">Whether the player has the blueprint of this name.</param>
    /// <param name="open">Opens a web address; the second argument says what it is.</param>
    public ScCraftingViewModel(ScCraftingLookups services, OnlineLookups lookups, Action<CraftingChoice> save, Func<Guid, string?> lastBought,
        Func<string, bool> owned, Action<string, string> open)
    {
        (_services, _lookups, _save, _lastBought, _owned, _open) = (services, lookups, save, lastBought, owned, open);
        (_search, _details) = (lookups.Scope(), lookups.Scope());
        Pricings = [new(null, "Terminal prices"), .. Enumerable.Range(1, UexMarketPrice.TopTier).Select(t => new ScCraftPricing(t, $"Players, quality {UexMarketPrice.QualityName(t)}"))];
        _pricing = Pricings[0];
        _system = Systems[0];
        Show();
    }

    /// <summary>What to search for, as typed.</summary>
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private string _searchStatus = "";
    [ObservableProperty] private bool _searching;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _loading;
    /// <summary>Something could not be looked up, so offer to try again.</summary>
    [ObservableProperty] private bool _needsLoad;
    /// <summary>The chosen blueprint's item, or "".</summary>
    [ObservableProperty] private string _name = "";
    [ObservableProperty] private string _craftTime = "";
    /// <summary>How many to make, as typed.</summary>
    [ObservableProperty] private string _quantity = "1";
    [ObservableProperty] private string _cost = "";
    [ObservableProperty] private string _costDetail = "";
    [ObservableProperty] private string _shopPrice = "";
    [ObservableProperty] private string _miningNote = "";
    /// <summary>The materials are known.</summary>
    [ObservableProperty] private bool _hasRecipe;
    [ObservableProperty] private ScCraftPricing _pricing;
    [ObservableProperty] private ScCraftSystem _system;

    /// <summary>What the materials can be priced at.</summary>
    public IReadOnlyList<ScCraftPricing> Pricings { get; }

    /// <summary>The star systems to mine in.</summary>
    public ObservableCollection<ScCraftSystem> Systems { get; } = [new("Stanton"), new("Pyro"), new("Nyx")];

    /// <summary>Search results.</summary>
    public ObservableCollection<ScCraftHit> Hits { get; } = new();

    /// <summary>What the blueprint needs.</summary>
    public ObservableCollection<ScCraftMaterialRow> Materials { get; } = new();

    /// <summary>What players ask for the finished item, by quality.</summary>
    public ObservableCollection<ScCraftAsk> Asks { get; } = new();

    /// <summary>Where to mine in the picked star system.</summary>
    public ObservableCollection<ScCraftStop> Stops { get; } = new();

    /// <summary>One line for the collapsed card.</summary>
    public string Summary => Name.Length == 0 ? "No blueprint picked" : Cost.Length == 0 ? Name : $"{Name} · {Cost}";

    partial void OnQuantityChanged(string value)
    {
        if (Amount is { } n && Name.Length > 0 && n != _choice.Quantity)
        {
            _choice.Quantity = n;
            _save(_choice);
        }
        Show();
    }

    // A ComboBox writes null while its list is replaced.
    partial void OnPricingChanged(ScCraftPricing value) { if (value is not null) Show(); }

    partial void OnSystemChanged(ScCraftSystem value)
    {
        if (value is null) return;
        // Picking the system the player is in goes back to following them.
        if (!_following) _systemPicked = !Same(value.Name, _playerSystem);
        Show();
    }

    /// <summary>Show this choice instead of the current one, forgetting searches and any lookup still running.</summary>
    internal void Load(CraftingChoice choice)
    {
        Forget();
        CloseSearch();
        _systemPicked = false;
        _choice = new CraftingChoice { BlueprintId = choice.BlueprintId, Name = choice.Name, Quantity = Math.Clamp(choice.Quantity, 1, MaxQuantity) };
        Name = _choice.BlueprintId.Length > 0 ? _choice.Name : "";
        Quantity = _choice.Quantity.ToString(Inv);
        Follow(_playerSystem);
        Show();
    }

    /// <summary>The player is in this star system (null: not known): mine there, unless they picked another.</summary>
    internal void Follow(string? system)
    {
        _playerSystem = system;
        if (_systemPicked || system is null || Same(System.Name, system) || Systems.FirstOrDefault(s => Same(s.Name, system)) is not { } here) return;
        _following = true;
        try { System = here; }
        finally { _following = false; }
    }

    [RelayCommand]
    private async Task SearchAsync()
    {
        var text = Query.Trim();
        if (Searching || text.Length == 0) return;
        if (text.Length < 2) { SearchStatus = "Type at least two letters."; return; }
        if (_lookups.Blocked is { } why) { SearchStatus = why; return; }
        using var run = _search.Begin();
        Searching = true;
        SearchStatus = "Searching…";
        try
        {
            var found = await run.AskAsync(ct => _services.Search(text, ct)).ConfigureAwait(true);
            _found = found ?? [];
            ShowHits();
            SearchStatus = found is null ? "The Star Citizen Wiki did not answer; try again later."
                : found.Count == 0 ? $"No blueprint is called “{text}”."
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
        _search.Cancel();
        Searching = false;
        _found = [];
        ShowHits();
        Query = SearchStatus = "";
    }

    /// <summary>The player's list of owned blueprints changed: mark the search results to match.</summary>
    internal void ShowHits()
    {
        Hits.Clear();
        foreach (var b in _found) Hits.Add(new(b.Id, b.Name, b.IsDefault || _owned(b.Name) ? "(Owned)" : "(Not Owned)", b.Type ?? ""));
    }

    [RelayCommand]
    private async Task PickAsync(ScCraftHit? hit)
    {
        if (hit is null) return;
        Forget();
        CloseSearch();
        _choice = new CraftingChoice { BlueprintId = hit.Id, Name = hit.Name, Quantity = Amount ?? 1 };
        Name = hit.Name;
        _save(_choice);
        await LookUpAsync().ConfigureAwait(true);
    }

    /// <summary>Look up whatever is still missing for the chosen blueprint.</summary>
    [RelayCommand]
    internal async Task LookUpAsync()
    {
        if (Loading || _choice.BlueprintId.Length == 0) return;
        if (_lookups.Blocked is not null) { Show(); return; }
        using var run = _details.Begin();
        Loading = true;
        Show();
        try
        {
            // Only an answer that is still wanted gets here, so it is for the blueprint that is still chosen.
            var recipe = _recipe ?? await run.AskAsync(ct => _services.Recipe(_choice.BlueprintId, ct)).ConfigureAwait(true);
            if (recipe is null) return;
            _recipe = recipe;
            Show();

            var keys = recipe.Ingredients.Select(i => i.CommodityKey).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(k => _sources.GetValueOrDefault(k) is null).ToList();
            var sources = run.AskAsync(ct => Task.WhenAll(keys.Select(k => _services.Source(k, ct))));
            var offers = recipe.ItemId is { } item && _offers is null ? run.AskAsync(ct => _services.ShopOffers(item, ct)) : Task.FromResult(_offers);
            var terminals = run.AskAsync(_services.TerminalPrices);
            var market = run.AskAsync(_services.MarketPrices);
            await Task.WhenAll(sources, offers, terminals, market).ConfigureAwait(true);
            foreach (var (key, source) in keys.Zip(await sources.ConfigureAwait(true))) _sources[key] = source;
            _offers = await offers.ConfigureAwait(true);
            _terminalPrices = await terminals.ConfigureAwait(true);
            _market = await market.ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (run.Token.IsCancellationRequested) { }   // Show offers to try again
        finally
        {
            if (run.IsLatest)
            {
                Loading = false;
                Show();
            }
        }
    }

    /// <summary>Open the item's listings on the UEX marketplace, or the marketplace when it was never listed.</summary>
    [RelayCommand]
    private void OpenListings()
        => _open(_recipe is { } r && CraftCost.MarketItemId(r, _market) is { } id ? $"{Marketplace}?id_item={id.ToString(Inv)}" : Marketplace, "the UEX marketplace");

    /// <summary>Open the page where a player lists something for sale on the UEX marketplace.</summary>
    [RelayCommand]
    private void OpenAdvertise() => _open(Marketplace + "advertise", "the UEX marketplace");

    /// <summary>The player bought or sold something: show where it was last bought.</summary>
    internal void Refresh() => Show();

    private const int MaxQuantity = 999;

    private int? Amount => int.TryParse(Quantity.Trim(), NumberStyles.None, Inv, out var n) && n is >= 1 and <= MaxQuantity ? n : null;

    /// <summary>Drop the blueprint's data and abandon any lookup still running.</summary>
    private void Forget()
    {
        _details.Cancel();
        Loading = false;
        _recipe = null;
        _offers = null;
        _sources = new(StringComparer.OrdinalIgnoreCase);
        _terminalPrices = [];
        _market = [];
    }

    private void Show()
    {
        var recipe = _recipe;
        HasRecipe = recipe is not null;
        CraftTime = recipe?.CraftTime is { } time ? "Takes " + Duration(time * (Amount ?? 1)) : "";
        Materials.Clear();
        Asks.Clear();
        Stops.Clear();
        Cost = CostDetail = ShopPrice = MiningNote = "";
        NeedsLoad = false;

        if (Name.Length == 0) Status = "Search for a blueprint to see what it needs, what it costs to make and where to mine for it.";
        else if (recipe is null)
        {
            NeedsLoad = !Loading;
            Status = Loading ? "Looking up the materials…" : _lookups.Blocked ?? "The Star Citizen Wiki did not answer.";
        }
        else
        {
            var missing = new List<string>();
            if (_terminalPrices.Count == 0 || _market.Count == 0) missing.Add("UEX did not send every price.");
            if (_offers is null && recipe.ItemId is not null || recipe.Ingredients.Any(i => _sources.GetValueOrDefault(i.CommodityKey) is null))
                missing.Add("The Star Citizen Wiki did not answer for everything.");
            NeedsLoad = missing.Count > 0 && !Loading;
            Status = Amount is null ? $"Enter how many to make, 1 to {MaxQuantity}."
                : Loading ? "Looking up prices and mining places…"
                : missing.Count > 0 && _lookups.Blocked is { } off ? off
                : string.Join(" ", missing);
            ShowMaterials(recipe, Amount ?? 1);
            ShowSelling(recipe);
            ShowMining(recipe, Amount ?? 1);
        }
        OnPropertyChanged(nameof(Summary));
    }

    private void ShowMaterials(ScRecipe recipe, int amount)
    {
        var priced = _terminalPrices.Count > 0 || _market.Count > 0;
        var cost = CraftCost.Of(recipe, _terminalPrices, _market, Pricing.Tier);
        foreach (var m in cost.Materials)
        {
            var i = m.Ingredient;
            var detail = !priced ? "" : m.Price is null ? (Pricing.Tier is null ? "No price found" : "No player lists this quality") : Explain(m.Price);
            if (i.Choice is { } c) detail = $"{(m.Counted ? "" : "Not counted. ")}Any {c.Pick} of {c.Of} will do. {detail}".TrimEnd();
            Materials.Add(new(i.Name, AmountOf(i, amount), !priced ? "" : m.Price is { } p ? Money(p.Cost * amount) : "?",
                detail, i.GameId is { } id ? _lastBought(id) ?? "" : ""));
        }
        if (!priced) return;
        var known = cost.Materials.Any(m => m.Counted && m.Price is not null);
        Cost = known ? $"{(cost.IsComplete ? "" : "at least ")}{Money(cost.Total * amount)} aUEC" : "Cost not known";
        var unpriced = cost.Materials.Where(m => m.Counted && m.Price is null).Select(m => m.Ingredient.Name).ToList();
        CostDetail = string.Join(" ", new[]
        {
            amount > 1 && known ? $"{Money(cost.Total)} each." : "",
            unpriced.Count > 0 && known ? $"Without {string.Join(", ", unpriced)}: no price found." : "",
        }.Where(s => s.Length > 0));
    }

    private static string Explain(MaterialPrice p)
    {
        var unit = p.PerScu ? $"{Money(p.UnitPrice)} per SCU" : $"{Money(p.UnitPrice)} each";
        return p.Source switch
        {
            MaterialPriceSource.Shop => $"{unit} at {p.Terminal}",
            MaterialPriceSource.SellValue => $"No terminal sells it. Counted at what it is worth: {p.Terminal} pays {unit}",
            _ => $"Players ask {unit}{(p.QualityTier > 0 ? $" at quality {UexMarketPrice.QualityName(p.QualityTier)}" : "")}, {Listings(p.Listings)}",
        };
    }

    private void ShowSelling(ScRecipe recipe)
    {
        if (_offers is { Count: > 0 } offers) ShopPrice = $"Shops sell it from {Money(offers[0].Price)} aUEC ({offers[0].Terminal})";
        else if (_offers is not null && !Loading) ShopPrice = "No shop is known to sell it.";
        foreach (var a in CraftCost.AskingPrices(recipe, _market))
            Asks.Add(new(a.QualityTier == 0 ? "Quality not given" : "Quality " + UexMarketPrice.QualityName(a.QualityTier), Money(a.Price), Listings(a.Listings)));
    }

    private void ShowMining(ScRecipe recipe, int amount)
    {
        var materials = recipe.Ingredients.Select(i => (Ingredient: i, Source: _sources.GetValueOrDefault(i.CommodityKey))).ToList();
        if (materials.All(m => m.Source is null)) return;
        foreach (var name in materials.SelectMany(m => m.Source?.Spots ?? []).Select(s => s.System).Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            if (!Systems.Any(s => Same(s.Name, name))) Systems.Add(new(name));
        var mineable = materials.Count(m => m.Source is { Spots.Count: > 0 });
        foreach (var s in Systems)
            s.Label = mineable == 0 ? s.Name : $"{s.Name} ({MiningPlan.For(materials, s.Name).Found} of {mineable})";

        var plan = MiningPlan.For(materials, System.Name);
        for (var n = 0; n < plan.Stops.Count; n++)
        {
            var stop = plan.Stops[n];
            var parent = stop.Parent is { } p && !Same(p, System.Name) && !Same(p, stop.Place) ? $" ({p})" : "";
            Stops.Add(new($"{(n + 1).ToString(Inv)}. {stop.Place}{parent}", stop.Finds.Select(f =>
            {
                var source = materials.First(m => ReferenceEquals(m.Ingredient, f.Ingredient)).Source!;
                var others = MiningPlan.Alternatives(source, System.Name, stop.Place, 3).Select(s => s.Place).ToList();
                return new ScCraftFind(f.Ingredient.Name, AmountOf(f.Ingredient, amount), string.Join(" · ", new[]
                {
                    string.Join(", ", f.Methods.Select(Method)), Odds(f.Spot), others.Count > 0 ? "also " + string.Join(", ", others) : "",
                }.Where(s => s.Length > 0)));
            }).ToList()));
        }

        var notes = plan.Elsewhere.Select(i => $"{i.Name}: not in {System.Name}, only in {string.Join(" and ",
                materials.First(m => ReferenceEquals(m.Ingredient, i)).Source!.Spots.Select(s => s.System).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))}.")
            .ToList();
        if (plan.Unknown.Count > 0) notes.Add($"No known mining place: {string.Join(", ", plan.Unknown.Select(i => i.Name))}.");
        MiningNote = string.Join("\n", notes);
    }

    private static string Odds(ScMiningSpot s)
    {
        var share = $"in {Percent(s.Share * 100)} of deposits";
        return s is { MinContent: { } min, MaxContent: { } max } ? $"{share}, {(min >= max ? "" : $"{Math.Round(min).ToString(Inv)}–")}{Math.Round(max).ToString(Inv)}% of each" : share;
    }

    private static string Percent(double value) => value < 1 ? "under 1%" : Math.Round(value).ToString(Inv) + "%";

    private static string Method(string method) => method.ToUpperInvariant() switch
    {
        "SHIP" => "Ship mining",
        "FPS" => "Hand mining",
        "GROUND VEHICLE" => "Vehicle mining",
        "HARVESTABLE" => "Pick by hand",
        _ => method,
    };

    private static string Listings(int count) => count switch { 0 => "none listed now", 1 => "1 listing", _ => $"{count.ToString("N0", Inv)} listings" };

    internal static string AmountOf(ScIngredient i, int times)
        => i.Scu is { } scu ? scu * times < 1 ? (scu * times * 100).ToString("#,0.##", Inv) + " cSCU" : (scu * times).ToString("#,0.##", Inv) + " SCU"
            : $"{(i.Count.GetValueOrDefault() * (long)times).ToString("N0", Inv)} ×";

    private static string Money(double value) => value is > 0 and < 1 ? "1" : Math.Round(value).ToString("N0", Inv);

    private static string Duration(TimeSpan t)
        => t.TotalMinutes < 1 ? $"{Math.Ceiling(t.TotalSeconds).ToString(Inv)} s"
            : t.TotalHours < 1 ? t.Seconds == 0 ? $"{t.Minutes} min" : $"{t.Minutes} min {t.Seconds} s"
            : t.Minutes == 0 ? $"{((int)t.TotalHours).ToString(Inv)} h" : $"{((int)t.TotalHours).ToString(Inv)} h {t.Minutes} min";

    private static bool Same(string? a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
