using Nexus.Core.Telemetry;
using Nexus.UI.Shell;
using OrbitOS.App.Services;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.ViewModels;

// The Crafting card: its lookups go to the Star Citizen Wiki and UEX, or to sample data in developer mode, where the
// player's own choice is neither shown nor changed. The star system and the purchases it uses stay on this PC.
public sealed partial class StarCitizenViewModel
{
    private readonly ScPurchaseHints _purchases = new();

    /// <summary>What a blueprint needs, what that costs and where to mine it.</summary>
    public ScCraftingViewModel Crafting { get; private set; } = null!;

    private void InitCrafting(Action? saveSettings)
    {
        Crafting = new ScCraftingViewModel(
            new ScCraftingLookups(
                (text, ct) => _runningDev ? ScSampleCrafting.Search(text) : Wiki.Value.SearchBlueprintsAsync(text, ct),
                (id, ct) => _runningDev ? ScSampleCrafting.Recipe(id) : Wiki.Value.GetRecipeAsync(id, ct),
                (key, ct) => _runningDev ? ScSampleCrafting.Source(key) : Wiki.Value.GetMaterialSourceAsync(key, ct),
                (id, ct) => _runningDev ? ScSampleCrafting.Offers() : Wiki.Value.GetShopOffersAsync(id, ct),
                ct => _runningDev ? ScSampleCrafting.TerminalPrices() : Uex.Value.GetAllCommodityPricesAsync(ct),
                ct => _runningDev ? ScSampleCrafting.MarketPrices() : Uex.Value.GetMarketPricesAsync(ct)),
            _lookups,
            choice =>
            {
                if (_runningDev) return;
                _settings().Crafting = choice;
                saveSettings?.Invoke();
            },
            _purchases.About,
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

    /// <summary>Tests: what the card says about where the player bought this material.</summary>
    internal string? PurchaseHint(Guid material) => _purchases.About(material);

    /// <summary>Remembers where the player asked to buy a material; the balance says later whether they did.</summary>
    private void NoteMaterial(GameLogEvent e)
    {
        if (e is LogStarted) _purchases.LogStarted(e.Timestamp);
        else if (e is CommodityTradeRequested trade)
            _purchases.Ask(trade, (_places.At(trade.Timestamp) ?? (_session.Location is { } code ? TradeLocation(code) : [])).LastOrDefault());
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
