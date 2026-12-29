using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;

namespace StarCitizen.Community.Crafting;

/// <summary>Where a material's price comes from.</summary>
public enum MaterialPriceSource
{
    /// <summary>A terminal sells it.</summary>
    Shop,
    /// <summary>No terminal sells it, but terminals buy it: what mined material is worth.</summary>
    SellValue,
    /// <summary>What players ask on the UEX marketplace.</summary>
    Players,
}

/// <summary>What the material for one item costs.</summary>
/// <param name="Cost">aUEC for the amount one item needs.</param>
/// <param name="UnitPrice">aUEC per SCU for a bulk material and for a countable one that terminals price by SCU, else per piece.</param>
/// <param name="PerScu">Whether <paramref name="UnitPrice"/> is per SCU.</param>
/// <param name="Source">Where the price is from.</param>
/// <param name="Terminal">The terminal with that price; null for <see cref="MaterialPriceSource.Players"/>.</param>
/// <param name="Listings">Open listings behind a player price.</param>
/// <param name="QualityTier">The quality tier of a player price.</param>
public sealed record MaterialPrice(double Cost, double UnitPrice, bool PerScu, MaterialPriceSource Source, string? Terminal, int Listings, int QualityTier);

/// <summary>A material with its price, or without one when nobody lists it.</summary>
/// <param name="Ingredient">The material.</param>
/// <param name="Price">Its price, when known.</param>
/// <param name="Counted">False for an option of a choice that is not among the cheapest, so not in the total.</param>
public sealed record MaterialCost(ScIngredient Ingredient, MaterialPrice? Price, bool Counted);

/// <summary>What it costs to make one item.</summary>
/// <param name="Materials">Every material, in the recipe's order.</param>
/// <param name="Total">aUEC for the counted materials that have a price.</param>
/// <param name="IsComplete">False when a needed material has no price, so the real cost is higher than <paramref name="Total"/>.</param>
public sealed record CraftCost(IReadOnlyList<MaterialCost> Materials, double Total, bool IsComplete)
{
    /// <summary>
    /// A hand-mined gem or plant is 0.001 SCU (the game's own item data, 5.0.0), which turns the terminals' price per SCU
    /// into one per piece.
    /// </summary>
    public const double PieceScu = 0.001;

    /// <summary>Works out the cost of a recipe.</summary>
    /// <param name="recipe">What is needed.</param>
    /// <param name="terminalPrices">Every commodity price (<see cref="UexClient.GetAllCommodityPricesAsync"/>).</param>
    /// <param name="market">Marketplace averages (<see cref="UexClient.GetMarketPricesAsync"/>).</param>
    /// <param name="qualityTier">
    /// Null prices materials at the terminals: the cheapest that sells it, else the best that buys it, else the cheapest
    /// that players ask. A tier (1 to 7) prices them at what players ask for that quality.
    /// </param>
    public static CraftCost Of(ScRecipe recipe, IReadOnlyList<UexCommodityPrice> terminalPrices, IReadOnlyList<UexMarketPrice> market, int? qualityTier = null)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(terminalPrices);
        ArgumentNullException.ThrowIfNull(market);
        var priced = recipe.Ingredients.Select(i => (Ingredient: i,
            Price: qualityTier is { } tier ? AskedByPlayers(i, market, tier) : AtTerminals(i, terminalPrices) ?? AskedByPlayers(i, market, null))).ToList();

        // Of a choice, count the cheapest options. One without a price is taken only when there are too few with one.
        var counted = new HashSet<ScIngredient>(ReferenceEqualityComparer.Instance);
        foreach (var p in priced.Where(p => p.Ingredient.Choice is null)) counted.Add(p.Ingredient);
        foreach (var choice in priced.Where(p => p.Ingredient.Choice is not null).GroupBy(p => p.Ingredient.Choice!))
            foreach (var p in choice.OrderBy(p => p.Price?.Cost ?? double.MaxValue).Take(choice.Key.Pick)) counted.Add(p.Ingredient);

        var materials = priced.Select(p => new MaterialCost(p.Ingredient, p.Price, counted.Contains(p.Ingredient))).ToList();
        return new CraftCost(materials, materials.Where(m => m.Counted).Sum(m => m.Price?.Cost ?? 0), materials.All(m => !m.Counted || m.Price is not null));
    }

    /// <summary>What players ask for a finished item, by quality; one price for each tier, those without a stated quality first.</summary>
    public static IReadOnlyList<UexMarketPrice> AskingPrices(ScRecipe recipe, IReadOnlyList<UexMarketPrice> market)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(market);
        return market.Where(m => IsItem(recipe, m) && m is { Selling: true, Unit: "unit" }).OrderBy(m => m.QualityTier).ToList();
    }

    /// <summary>UEX's id for the finished item, for a link to its listings; null when it was never listed.</summary>
    public static int? MarketItemId(ScRecipe recipe, IReadOnlyList<UexMarketPrice> market)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(market);
        return market.FirstOrDefault(m => IsItem(recipe, m))?.IdItem;
    }

    private static bool IsItem(ScRecipe recipe, UexMarketPrice m)
        => m.GameId is { } id && recipe.ItemId is { } wanted ? id == wanted : Same(m.ItemName, recipe.Name);

    private static MaterialPrice? AtTerminals(ScIngredient i, IReadOnlyList<UexCommodityPrice> prices)
    {
        var scu = i.Scu ?? i.Count.GetValueOrDefault() * PieceScu;
        var rows = prices.Where(p => Same(p.CommodityName, i.Name)).ToList();
        if (rows.Where(p => p.PriceBuy > 0).OrderBy(p => p.IsSoldOut).ThenBy(p => p.PriceBuy).FirstOrDefault() is { } shop)
            return new(shop.PriceBuy * scu, shop.PriceBuy, true, MaterialPriceSource.Shop, shop.TerminalName, 0, 0);
        return rows.Where(p => p.PriceSell > 0).MaxBy(p => p.PriceSell) is { } buyer
            ? new(buyer.PriceSell * scu, buyer.PriceSell, true, MaterialPriceSource.SellValue, buyer.TerminalName, 0, 0) : null;
    }

    private static MaterialPrice? AskedByPlayers(ScIngredient i, IReadOnlyList<UexMarketPrice> market, int? tier)
    {
        // Sellers also list by the box or crate, whose size UEX doesn't give, and bulk goods by a "unit" that could be any size.
        var asked = market.Where(m => m.Selling && (tier is null || m.QualityTier == tier) && Same(m.ItemName, i.Name))
            .Select(m => (Row: m, Price: (i.Scu is not null, m.Unit) switch
            {
                (true, "scu") => m.Price,
                (true, "cscu") => m.Price * 100,
                (false, "unit") => m.Price,
                _ => (double?)null,
            })).Where(m => m.Price is not null).ToList();
        // A price somebody asks today beats an average of listings that are gone.
        var open = asked.Where(m => m.Row.Listings > 0).ToList();
        if ((open.Count > 0 ? open : asked).OrderBy(m => m.Price).FirstOrDefault() is not { Price: { } price, Row: var row }) return null;
        return new(price * (i.Scu ?? i.Count.GetValueOrDefault()), price, i.Scu is not null, MaterialPriceSource.Players, null, row.Listings, row.QualityTier);
    }

    private static bool Same(string a, string b) => string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
}
