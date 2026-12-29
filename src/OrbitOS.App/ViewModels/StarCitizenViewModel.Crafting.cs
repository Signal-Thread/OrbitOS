using Nexus.Core.Telemetry;
using Nexus.UI.Shell;
using OrbitOS.App.Services;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.ViewModels;

// The Crafting card: its lookups go to the Star Citizen Wiki and UEX, or to sample data in developer mode, where the
// player's own choice is neither shown nor changed. The star system and the purchases it uses stay on this PC.
public sealed partial class StarCitizenViewModel
{
    private readonly Dictionary<Guid, (decimal Scu, string Place)> _bought = new();

    /// <summary>What a blueprint needs, what that costs and where to mine it.</summary>
    public ScCraftingViewModel Crafting { get; private set; } = null!;

    private void InitCrafting(Action? saveSettings)
    {
        Crafting = new ScCraftingViewModel(
            new ScCraftingLookups(
                text => _runningDev ? ScSampleCrafting.Search(text) : Wiki.Value.SearchBlueprintsAsync(text),
                id => _runningDev ? ScSampleCrafting.Recipe(id) : Wiki.Value.GetRecipeAsync(id),
                key => _runningDev ? ScSampleCrafting.Source(key) : Wiki.Value.GetMaterialSourceAsync(key),
                id => _runningDev ? ScSampleCrafting.Offers() : Wiki.Value.GetShopOffersAsync(id),
                () => _runningDev ? ScSampleCrafting.TerminalPrices() : Uex.Value.GetAllCommodityPricesAsync(),
                () => _runningDev ? ScSampleCrafting.MarketPrices() : Uex.Value.GetMarketPricesAsync()),
            () => _runningDev || _settings().UseCommunityData ? null : "Online lookups are off in Settings.",
            choice =>
            {
                if (_runningDev) return;
                _settings().Crafting = choice;
                saveSettings?.Invoke();
            },
            LastBought,
            name => _owned.Has(name),
            (url, what) => SystemShell.Open(url, what));
        Crafting.Load(_settings().Crafting);
    }

    /// <summary>On start: the player's blueprint, or the sample one, with its materials.</summary>
    private void ShowCrafting()
    {
        Crafting.Load(_runningDev ? ScSampleCrafting.Choice : _settings().Crafting);
        Crafting.LookUpAsync().Forget("Star Citizen: crafting");
    }

    /// <summary>Where the player last bought this material, since some may still be there, or null.</summary>
    internal string? LastBought(Guid material)
        => _bought.TryGetValue(material, out var b) ? $"You last bought {b.Scu.ToString("#,0.##", Inv)} SCU at {b.Place}, so some may be there or in your ship" : null;

    /// <summary>
    /// Game.log names the material and amount of a trade, so remember where the player last bought each one. It never lists
    /// what is stored where, and selling some means the rest may be anywhere.
    /// </summary>
    private void NoteMaterial(GameLogEvent e)
    {
        if (e is LogStarted) _bought.Clear();
        else if (e is CommodityTradeRequested { ResourceGuid: { } id } trade)
        {
            var place = _tradeLocationIsLive && trade.Timestamp >= _startedAt && _tradeLocation.Count > 0 ? _tradeLocation[^1]
                : _session.Location is { } code && TradeLocation(code) is { Count: > 0 } path ? path[^1] : null;
            if (trade is { Selling: false, Scu: { } scu and > 0 } && place is not null)
                _bought[id] = (_bought.TryGetValue(id, out var b) && b.Place == place ? b.Scu + scu : scu, place);
            else _bought.Remove(id);
        }
        else return;
        Crafting.Refresh();
    }

    /// <summary>The star system in a place's path, or null when it doesn't say.</summary>
    internal static string? SystemOf(IReadOnlyList<string> location)
    {
        foreach (var part in location)
        {
            var name = part.EndsWith(" System", StringComparison.OrdinalIgnoreCase) ? part[..^7] : part;
            if (name.ToUpperInvariant() is "STANTON" or "PYRO" or "NYX") return name;
        }
        return null;
    }
}
