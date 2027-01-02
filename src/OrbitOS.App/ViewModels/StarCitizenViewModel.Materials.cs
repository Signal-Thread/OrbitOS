using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using OrbitOS.App.Telemetry;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.ViewModels;

// The Mining and Salvage cards: what a scanner signature is, where to sell or refine the haul, time spent, and
// refinery notifications. The telemetry only says that the player is mining or salvaging (operator mode); it reports
// no rock, laser, hopper or cargo data, so the rest is a lookup the player drives.
public sealed partial class StarCitizenViewModel
{
    /// <summary>How many collected orders are remembered: more than one Game.log is likely to report.</summary>
    private const int MaxCollectedOrders = 50;

    private readonly ScRefineryOrders _refineryOrders = new();

    /// <summary>Time in mining mode this session; "—" before the first.</summary>
    [ObservableProperty] private string _miningTime = "—";
    /// <summary>Time in salvage mode this session; "—" before the first.</summary>
    [ObservableProperty] private string _salvageTime = "—";

    /// <summary>The scanner signature typed on the Mining card.</summary>
    [ObservableProperty] private string _rockSignature = "";
    [ObservableProperty] private string _rockResult = "";
    /// <summary>The scanner signature typed on the Salvage card.</summary>
    [ObservableProperty] private string _wreckSignature = "";
    [ObservableProperty] private string _wreckResult = "";

    /// <summary>Finished refinery orders that wait to be collected, newest first.</summary>
    public ObservableCollection<RefineryOrder> RefineryOrders => _refineryOrders.Waiting;

    /// <summary>Ore prices and refineries.</summary>
    public ScMarketViewModel MiningMarket { get; private set; } = null!;

    /// <summary>Salvage material prices.</summary>
    public ScMarketViewModel SalvageMarket { get; private set; } = null!;

    private void InitMaterials()
    {
        string[] gems = ["Hadanite", "Dolivine", "Aphorite", "Janalite", "Beradom", "Glacosite", "Feynmaline"];
        MiningMarket = Market("mining", [.. ScSignatures.Ores.Select(o => o.Ore), .. gems]);
        // UEX's names. The last three are what structural salvage yields before it is refined.
        SalvageMarket = Market("salvage", ["Recycled Material Composite", "Construction Materials", "Construction Material Salvage",
            "Construction Material Rubble", "Construction Material Pebbles"]);

        ScMarketViewModel Market(string card, IReadOnlyList<string> materials) => new(materials, ct => FetchMarketAsync(card, ct), _lookups, () => Clock());
    }

    private async Task<ScMarketData?> FetchMarketAsync(string card, CancellationToken ct)
    {
        _usage?.Count(UsageMetrics.MarketPrices, ("card", card));
        if (OnSample) return ScSampleMarket.Create(Clock());
        var uex = Community.Uex;
        var refined = uex.GetAllCommodityPricesAsync(ct);
        var raw = uex.GetAllRawCommodityPricesAsync(ct);
        var yields = uex.GetRefineryYieldsAsync(ct);
        var terminals = uex.GetTerminalsAsync(type: null, ct);
        await Task.WhenAll(refined, raw, yields, terminals).ConfigureAwait(true);
        var data = new ScMarketData(await refined, await raw, await yields, await terminals);
        return data.Refined.Count == 0 && data.Raw.Count == 0 ? null : data;
    }

    partial void OnRockSignatureChanged(string value) => RockResult = Signature(value, ScSignatures.Rocks, "No single ore fits. The cluster may be mixed.");

    partial void OnWreckSignatureChanged(string value) => WreckResult = Signature(value, ScSignatures.Wrecks, "No salvage fits that number.");

    private static string Signature(string text, Func<int, IReadOnlyList<string>> lookup, string none)
        => ScSignatures.Parse(text) is not { } n ? "" : lookup(n) is { Count: > 0 } found ? string.Join(" or ", found) : none;

    /// <summary>A finished order goes on the Mining card, unless the list of jobs read off the screen says it already.</summary>
    private void NoteRefinery(GameLogEvent e)
    {
        _refineryOrders.Apply(e, _settings().CollectedRefineryOrders);
        if (e is HudNotification n && RefineryOrders is [var order, ..] && order == new RefineryOrder(n.Timestamp, n.Text.Replace('\n', ' '))
            && KnownRefineryJob(order.Text, order.At) is { } job)
        {
            RefineryOrders.RemoveAt(0);
            _orderOfJob[job] = order;
        }
    }

    /// <summary>The player collected this order: take it off the Mining card, also when the log is read again.</summary>
    [RelayCommand]
    private void CollectRefineryOrder(RefineryOrder order)
    {
        RefineryOrders.Remove(order);
        if (OnSample) return;
        var settings = _settings();
        settings.CollectedRefineryOrders = [.. settings.CollectedRefineryOrders.TakeLast(MaxCollectedOrders - 1), order];
        _saveSettings?.Invoke();
    }

    private string TimeSpent(string activity)
        => _activityLedger.Totals.TryGetValue(activity, out var t) && t.Time > TimeSpan.Zero ? Elapsed(t.Time) : None;
}
