using OrbitOS.App.Settings;
using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Services;

/// <summary>Developer mode: a rifle with made-up prices and mining places. No network.</summary>
internal static class ScSampleCrafting
{
    private const string Id = "sample-rifle", Name = "Parallax Energy Assault Rifle", Owned = "Karna Rifle";

    /// <summary>The blueprint the card starts with.</summary>
    public static CraftingChoice Choice => new() { BlueprintId = Id, Name = Name };

    public static Task<IReadOnlyList<ScBlueprint>?> Search(string text)
        => Task.FromResult<IReadOnlyList<ScBlueprint>?>(new ScBlueprint[] { new(Id, Name, "FPS Weapon", 4, false), new(Owned, Owned, "FPS Weapon", 2, false) }
            .Where(b => b.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList());

    public static Task<ScRecipe?> Recipe(string id) => Task.FromResult<ScRecipe?>(new(id, id == Owned ? Owned : Name, Guid.Empty, TimeSpan.FromMinutes(3),
        [new("Tungsten", null, 0.04, null, "tungsten"), new("Gold", null, 0.02, null, "gold"), new("Hadanite", null, null, 7, "hadanite"), new("Carinite", null, null, 1, "carinite")]));

    public static Task<ScMaterialSource?> Source(string key) => Task.FromResult<ScMaterialSource?>(key switch
    {
        "tungsten" => new("Tungsten (Ore)", ["Ship"], [Spot("ARC L1", "Stanton", "Stanton", 0.15, 0.285, 34, 90), Spot("HUR L2", "Stanton", "Stanton", 0.15, 0.285, 34, 90),
            Spot("PYR3 L1", "Pyro", "Pyro", 0.1, 0.285, 34, 90), Spot("Glaciem Ring", "Nyx", "Nyx", 0.1, 0.1, 5, 10)]),
        "gold" => new("Gold (Ore)", ["Ship"], [Spot("ARC L5", "Stanton", "Stanton", 0.15, 0.18, 34, 90), Spot("Ignis", "Pyro", "Pyro V", 0.075, 0.18, 34, 90), Spot("Glaciem Ring", "Nyx", "Nyx", 0.1, 0.2, 2, 10)]),
        "hadanite" => new("Hadanite", ["FPS"], [Spot("Daymar", "Stanton", "Crusader", 0.25, 0.06, 50, 100), Spot("Aberdeen", "Stanton", "Hurston", 0.25, 0.06, 50, 100), Spot("Adir", "Pyro", "Pyro V", 0.125, 0.06, 50, 100)]),
        _ => new(key, [], []),
    });

    public static Task<IReadOnlyList<ScShopOffer>?> Offers() => Task.FromResult<IReadOnlyList<ScShopOffer>?>([]);

    public static Task<IReadOnlyList<UexCommodityPrice>> TerminalPrices() => Task.FromResult<IReadOnlyList<UexCommodityPrice>>(
        [Price("Tungsten", "TDD - Area18", buy: 8_250), Price("Gold", "Admin - Everus Harbor", buy: 24_400), Price("Hadanite", "TDD - Area18", sell: 600_000)]);

    public static Task<IReadOnlyList<UexMarketPrice>> MarketPrices() => Task.FromResult<IReadOnlyList<UexMarketPrice>>(
    [
        new(1, "Carinite", null, 2, true, "unit", 93_500, 7), new(1, "Carinite", null, 5, true, "unit", 410_000, 9), new(2, "Hadanite", null, 5, true, "unit", 90_000, 4),
        new(3, "Tungsten", null, 5, true, "scu", 2_900_000, 5), new(4, "Gold", null, 5, true, "scu", 3_100_000, 3),
        new(5, Name, null, 2, true, "unit", 450_000, 2), new(5, Name, null, 5, true, "unit", 2_400_000, 6), new(5, Name, null, 7, true, "unit", 9_500_000, 1),
    ]);

    private static ScMiningSpot Spot(string place, string system, string parent, double group, double share, double min, double max)
        => new(place, system, parent, group, share, min, max, group * share * (min + max) / 200);

    private static UexCommodityPrice Price(string name, string terminal, double buy = 0, double sell = 0)
        => new(0, name, null, 0, terminal, null, null, null, buy, sell, null, null, null, null);
}
