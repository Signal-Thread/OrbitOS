using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexus.Core.Telemetry;
using OrbitOS.App.Services;
using StarCitizen.Community.Uex;

namespace OrbitOS.App.ViewModels;

/// <summary>What a route search needs from UEX, or from the sample market.</summary>
/// <param name="Prices">Every commodity price.</param>
/// <param name="Terminals">Every commodity terminal.</param>
/// <param name="MarkArmistice">The same terminals, marked with whether they are in an armistice zone; null when that is not known.</param>
/// <param name="IllegalGoods">The commodities that are illegal somewhere; null when that is not known.</param>
public sealed record ScTradeRouteLookups(
    Func<CancellationToken, Task<IReadOnlyList<UexCommodityPrice>>> Prices,
    Func<CancellationToken, Task<IReadOnlyList<UexTerminal>>> Terminals,
    Func<IReadOnlyList<UexTerminal>, CancellationToken, Task<IReadOnlyList<UexTerminal>?>> MarkArmistice,
    Func<CancellationToken, Task<IReadOnlySet<int>?>> IllegalGoods);

/// <summary>
/// The Trade routes card: a chain of trades from where the player is that ends in a loop to repeat. In space, or at
/// a place with nothing worth carrying, the route starts with a jump to the first pick-up. Every UEX list is
/// downloaded whole and the planning runs here, so location, cargo and balance never leave this PC.
/// A search uses what the card said when it started. Changing a choice ends it, and a route on the card says so or goes.
/// </summary>
public sealed partial class ScTradeRoutesViewModel : ObservableObject
{
    private const string Intro = "Plans from where you are until the route loops. Your location, cargo and balance stay on this PC.";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly ScTradeRouteLookups _services;
    private readonly OnlineLookups _lookups;
    private readonly LookupScope _search;
    private readonly Action<bool> _saveArmisticeOnly;
    private readonly Action _searched;
    private readonly Func<DateTimeOffset> _clock;
    private IReadOnlyList<string> _location = [];
    // What the card filled in itself. A field still holding its auto value follows the game; one the player typed is left alone.
    private string _autoCargo = "", _autoBudget = "";
    private bool _following, _hasSearched;

    /// <summary>Creates the card's state.</summary>
    /// <param name="services">UEX, or sample data.</param>
    /// <param name="lookups">Whether the player allows a lookup.</param>
    /// <param name="armisticeOnly">The saved choice.</param>
    /// <param name="saveArmisticeOnly">Keeps that choice.</param>
    /// <param name="searched">Called for each search that starts, for the usage count.</param>
    /// <param name="clock">The clock, for the age of price reports.</param>
    public ScTradeRoutesViewModel(ScTradeRouteLookups services, OnlineLookups lookups, bool armisticeOnly, Action<bool> saveArmisticeOnly,
        Action searched, Func<DateTimeOffset> clock)
    {
        (_services, _lookups, _search, _saveArmisticeOnly, _searched, _clock) = (services, lookups, lookups.Scope(), saveArmisticeOnly, searched, clock);
        _armisticeOnly = armisticeOnly;
    }

    [ObservableProperty] private string _status = Intro;
    [ObservableProperty] private bool _busy;
    /// <summary>Hold size in SCU: the ship's, unless the player typed one.</summary>
    [ObservableProperty] private string _cargo = "";
    /// <summary>aUEC to spend: the balance, unless the player typed an amount.</summary>
    [ObservableProperty] private string _budget = "";
    /// <summary>The most trades in a route, loop included.</summary>
    [ObservableProperty] private string _maxLegs = "4";
    [ObservableProperty] private bool _stayInSystem = true;
    [ObservableProperty] private bool _includeIllegal;
    /// <summary>Buy and sell only inside armistice zones. Saved in the settings, so it is still on next time.</summary>
    [ObservableProperty] private bool _armisticeOnly;
    /// <summary>What the route on the card was planned for; blank without a route.</summary>
    [ObservableProperty] private string _plannedFor = "";
    /// <summary>The empty trip to the first pick-up; blank when trading starts where the player is.</summary>
    [ObservableProperty] private string _travel = "";
    /// <summary>Heading over the loop, with what a lap earns; blank without a route.</summary>
    [ObservableProperty] private string _loopTitle = "";

    /// <summary>Trades made once, on the way into the loop.</summary>
    public ObservableCollection<TradeLegLine> LeadIn { get; } = [];
    /// <summary>Trades to repeat.</summary>
    public ObservableCollection<TradeLegLine> Loop { get; } = [];

    /// <summary>One line for the collapsed card.</summary>
    public string Summary => LoopTitle.Length > 0 ? LoopTitle : Status;

    partial void OnArmisticeOnlyChanged(bool value)
    {
        _saveArmisticeOnly(value);
        ChoiceChanged("The armistice choice", breaksRoute: true);
    }

    partial void OnStayInSystemChanged(bool value) => ChoiceChanged("The star system choice", breaksRoute: true);
    partial void OnIncludeIllegalChanged(bool value) => ChoiceChanged("The illegal goods choice", breaksRoute: true);
    partial void OnMaxLegsChanged(string value) => ChoiceChanged("The number of trips", breaksRoute: false);
    partial void OnCargoChanged(string value) => ChoiceChanged("Your cargo space", breaksRoute: false);
    partial void OnBudgetChanged(string value) => ChoiceChanged("Your budget", breaksRoute: false);

    /// <summary>
    /// The player changed what to plan for. A search for the old choice ends. A route that may break the new one goes; one
    /// that only no longer matches the amounts stays, since the player may be flying it, but says that it is out of date.
    /// </summary>
    private void ChoiceChanged(string what, bool breaksRoute)
    {
        if (_following || !_hasSearched) return;
        _search.Cancel();
        Busy = false;
        if (breaksRoute) ClearRoute();
        Status = PlannedFor.Length > 0 ? $"This route is out of date. {what} changed: press Find trade routes again."
            : $"{what} changed: press Find trade routes again.";
    }

    /// <summary>
    /// Every dashboard tick: follow the game into the fields the player has not changed, and note where they are. A route
    /// or search is left alone: <see cref="PlannedFor"/> says what it is for.
    /// </summary>
    /// <param name="location">Where the player is, outermost first.</param>
    /// <param name="cargo">The ship's hold in SCU, 0 when it is not known, or null while there is no ship to go by.</param>
    /// <param name="balance">The balance, or null when it is not known.</param>
    internal void Follow(IReadOnlyList<string> location, int? cargo, long? balance)
    {
        _location = location;
        _following = true;
        try
        {
            if (cargo is { } scu)
            {
                var live = scu > 0 ? scu.ToString(Inv) : "";
                if (Cargo == _autoCargo) Cargo = live;
                _autoCargo = live;
            }
            if (balance is { } auec)
            {
                var live = auec.ToString("N0", Inv);
                if (Budget == _autoBudget) Budget = live;
                _autoBudget = live;
            }
        }
        finally { _following = false; }
    }

    /// <summary>Fetches UEX's lists (or developer mode's sample market) and plans a route from the player's location.</summary>
    [RelayCommand]
    private async Task FindAsync()
    {
        if (Busy) return;
        if (_lookups.Blocked is { } why) { Status = why; return; }
        if (!TryWhole(Cargo, out var cargo) || cargo is < 1 or > 100_000) { Status = "Enter your cargo space in SCU (it fills in by itself once your ship's specs are found)."; return; }
        if (!TryWhole(Budget, out var budget) || budget < 1) { Status = "Enter how much aUEC you can spend."; return; }
        if (!TryWhole(MaxLegs, out var legs) || legs is < 2 or > UexRoutePlanner.MaxLegs) { Status = $"Trades must be a whole number from 2 to {UexRoutePlanner.MaxLegs}."; return; }

        // Everything the route depends on, as it is now: the game goes on while the lists are fetched.
        var includeIllegal = IncludeIllegal;
        var request = new UexRouteRequest((int)cargo, budget)
        {
            Location = _location, MaxLegs = (int)legs, StayInSystem = StayInSystem, ArmisticeOnly = ArmisticeOnly,
        };

        _searched();
        _hasSearched = true;
        using var run = _search.Begin();
        Busy = true;
        ClearRoute();
        Status = "Fetching prices…";
        try
        {
            var prices = await run.AskAsync(_services.Prices).ConfigureAwait(true);
            var terminals = await run.AskAsync(_services.Terminals).ConfigureAwait(true);
            if (prices.Count == 0 || terminals.Count == 0) { Status = "UEX did not answer; try again later."; return; }
            if (request.ArmisticeOnly)
            {
                if (await run.AskAsync(ct => _services.MarkArmistice(terminals, ct)).ConfigureAwait(true) is not { } marked)
                {
                    Status = "UEX did not say which places are armistice zones, so no route was planned; try again later.";
                    return;
                }
                terminals = marked;
            }
            if (!includeIllegal)
            {
                if (await run.AskAsync(_services.IllegalGoods).ConfigureAwait(true) is not { } illegal)
                {
                    Status = "UEX did not say which goods are illegal, so no route was planned. Try again later, or turn on Include illegal goods.";
                    return;
                }
                request = request with { ExcludedCommodities = illegal };
            }

            Status = "Planning…";
            var plan = await run.AskAsync(ct => Task.Run(() => UexRoutePlanner.Plan(prices, terminals, request, ct), ct)).ConfigureAwait(true);
            if (plan is null)
            {
                Status = !request.ArmisticeOnly ? "No profitable route fits this cargo and budget."
                    : "No profitable route between armistice zones fits this cargo and budget."
                      + (request.StayInSystem ? " Your star system may have few of them: try without Stay in one star system." : "");
                return;
            }
            Show(plan, request);
            if (request.StayInSystem && request.Location.Count > 0 && plan.TravelTo is not null && UexRoutePlanner.FindSystem(terminals, request.Location) is null)
                Status += " Your star system isn't known, so the first pick-up may be in another one.";
        }
        catch (OperationCanceledException) when (run.Token.IsCancellationRequested)
        {
            if (run.IsLatest) Status = _lookups.Stopped;
        }
        catch (Exception ex)
        {
            Failures.Report("Trade routes: plan", ex);
            if (run.IsLatest) Status = "Couldn't plan a route: " + ex.Message;
        }
        finally { if (run.IsLatest) Busy = false; }
    }

    /// <summary>Puts a planned route on the card.</summary>
    internal void Show(UexRoutePlan plan, UexRouteRequest request)
    {
        ClearRoute();
        Status = plan switch
        {
            { TravelTo: null, Origin: { } o } => $"Starting at {o.PlaceName}, where you are.",
            { Origin: { IsArmistice: not true } o } when request.ArmisticeOnly => $"{o.PlaceName} isn't listed as an armistice zone, so start with a jump.",
            { Origin: { } o } => $"Nothing worth carrying from {o.PlaceName}, so start with a jump.",
            _ when request.Location.Count > 0 => "You're not at a market, so start with a jump.",
            _ => "Your location isn't known, so this starts at the best pick-up.",
        };
        PlannedFor = $"Planned for {request.CargoScu.ToString("N0", Inv)} SCU, {request.Budget.ToString("N0", Inv)} aUEC and up to {request.MaxLegs.ToString(Inv)} trips"
            + (request.Location.Count > 0 ? $", from {request.Location[^1]}." : ".");
        if (plan.TravelTo is { } to) Travel = $"Jump to {Place(to)}";
        var n = 0;
        var now = _clock();
        foreach (var leg in plan.LeadIn) LeadIn.Add(Line(++n, leg));
        foreach (var leg in plan.Loop) Loop.Add(Line(++n, leg));
        LoopTitle = $"Loop: repeat these {plan.Loop.Count} trips · +{plan.LoopProfit.ToString("N0", Inv)} aUEC a lap";

        static string Place(UexTerminal t) => t.BodyName is { } body && body != t.PlaceName ? $"{t.PlaceName} ({body})" : t.PlaceName;
        TradeLegLine Line(int number, UexRouteLeg leg) => new(
            $"{number.ToString(Inv)}. {leg.From.PlaceName} → {Place(leg.To)}",
            leg.CommodityName is null ? "Fly back empty: nothing profitable to carry"
                : $"Buy {leg.Scu.ToString("N0", Inv)} SCU {leg.CommodityName} at {leg.BuyPrice.ToString("N0", Inv)}, sell at {leg.SellPrice.ToString("N0", Inv)}",
            leg.CommodityName is null ? "" : $"+{leg.Profit.ToString("N0", Inv)} aUEC",
            leg.CommodityName is null ? "" : StockReport(leg.Stock, now - leg.ReportedAt));
    }

    /// <summary>What was for sale when a player last looked, and how long ago: old reports are the ones to doubt.</summary>
    internal static string StockReport(double? stock, TimeSpan? age)
    {
        if (stock is null && age is null) return "";
        var amount = stock is { } scu ? $"{scu.ToString("N0", Inv)} SCU in stock, reported" : "Stock not known, price reported";
        if (age is not { } a) return amount + " at an unknown time";
        return a.TotalHours < 1 ? amount + " within the hour"
            : a.TotalHours < 48 ? $"{amount} {((int)a.TotalHours).ToString(Inv)} h ago"
            : $"{amount} {((int)a.TotalDays).ToString("N0", Inv)} days ago";
    }

    /// <summary>Drops the route and abandons a search in progress (developer mode was switched).</summary>
    internal void Reset()
    {
        _search.Cancel();
        _hasSearched = Busy = false;
        ClearRoute();
        Status = Intro;
        _following = true;
        if (Cargo == _autoCargo) Cargo = "";
        if (Budget == _autoBudget) Budget = "";
        _autoCargo = _autoBudget = "";
        _following = false;
    }

    private void ClearRoute()
    {
        LeadIn.Clear();
        Loop.Clear();
        Travel = LoopTitle = PlannedFor = "";
    }

    private static bool TryWhole(string text, out long value)
        => long.TryParse(text.Replace(" ", "", StringComparison.Ordinal), NumberStyles.AllowThousands, Inv, out value);
}

/// <summary>One trip on the Trade routes card, ready to show.</summary>
/// <param name="Route">"1. Everus Harbor → Area18 (ArcCorp)".</param>
/// <param name="Trade">What to buy and sell, or that the hold stays empty.</param>
/// <param name="Profit">"+57,600 aUEC", or blank for an empty trip.</param>
/// <param name="Stock">"400 SCU in stock, reported 3 h ago"; blank for an empty trip or when nothing is known.</param>
public sealed record TradeLegLine(string Route, string Trade, string Profit, string Stock = "");
