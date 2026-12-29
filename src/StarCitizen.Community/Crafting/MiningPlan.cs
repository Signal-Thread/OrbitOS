using StarCitizen.Community.Wiki;

namespace StarCitizen.Community.Crafting;

/// <summary>A material to gather at a <see cref="MiningStop"/>.</summary>
/// <param name="Ingredient">The material.</param>
/// <param name="Spot">How likely it is there.</param>
/// <param name="Methods">How it is gathered.</param>
public sealed record MiningFind(ScIngredient Ingredient, ScMiningSpot Spot, IReadOnlyList<string> Methods);

/// <summary>A place to go, with everything it has that no earlier stop is for.</summary>
public sealed record MiningStop(string Place, string? Parent, IReadOnlyList<MiningFind> Finds);

/// <summary>Where to mine what a recipe needs, in one star system.</summary>
/// <param name="System">The star system.</param>
/// <param name="Stops">Where to go, the stop that covers most first; together they have every material the system has.</param>
/// <param name="Elsewhere">Materials that are only found in other star systems.</param>
/// <param name="Unknown">Materials with no known mining place.</param>
public sealed record MiningPlan(string System, IReadOnlyList<MiningStop> Stops, IReadOnlyList<ScIngredient> Elsewhere, IReadOnlyList<ScIngredient> Unknown)
{
    /// <summary>How many of the materials can be mined in <see cref="System"/>.</summary>
    public int Found => Stops.Sum(s => s.Finds.Count);

    /// <summary>Plans the fewest stops, by picking each time the place that covers most of what is still missing.</summary>
    /// <param name="materials">Each material with its places, or null when those could not be looked up.</param>
    /// <param name="system">The star system to stay in.</param>
    public static MiningPlan For(IReadOnlyList<(ScIngredient Ingredient, ScMaterialSource? Source)> materials, string system)
    {
        ArgumentNullException.ThrowIfNull(materials);
        var elsewhere = new List<ScIngredient>();
        var unknown = new List<ScIngredient>();
        var here = new List<(MiningFind Find, double Quality)>();
        foreach (var (ingredient, source) in materials)
        {
            if (source is null) continue;
            var spots = source.Spots.Where(s => Same(s.System, system)).ToList();
            if (spots.Count == 0) { (source.Spots.Count == 0 ? unknown : elsewhere).Add(ingredient); continue; }
            var best = spots.Max(s => s.Score);
            here.AddRange(spots.Select(s => (new MiningFind(ingredient, s, source.Methods), best > 0 ? s.Score / best : 1)));
        }

        var stops = new List<MiningStop>();
        while (here.Count > 0)
        {
            // Half for having the material at all, half for how good the place is compared with the best one for it: two
            // materials in one place win over the best place for either, unless it hardly has them.
            var pick = here.GroupBy(h => (h.Find.Spot.Place, h.Find.Spot.Parent))
                .OrderByDescending(g => g.DistinctBy(h => h.Find.Ingredient, ReferenceEqualityComparer.Instance).Sum(h => 0.5 + h.Quality / 2))
                .ThenBy(g => g.Key.Place, StringComparer.OrdinalIgnoreCase).First();
            var finds = pick.OrderByDescending(h => h.Quality).Select(h => h.Find).DistinctBy(f => f.Ingredient, ReferenceEqualityComparer.Instance).ToList();
            stops.Add(new MiningStop(pick.Key.Place, pick.Key.Parent, finds));
            here.RemoveAll(h => finds.Any(f => ReferenceEquals(f.Ingredient, h.Find.Ingredient)));
        }
        return new MiningPlan(system, stops, elsewhere, unknown);
    }

    /// <summary>The next best places in the plan's star system for a material, after <paramref name="not"/>.</summary>
    public static IReadOnlyList<ScMiningSpot> Alternatives(ScMaterialSource source, string system, string not, int count)
    {
        ArgumentNullException.ThrowIfNull(source);
        return source.Spots.Where(s => Same(s.System, system) && !Same(s.Place, not)).OrderByDescending(s => s.Score).Take(count).ToList();
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
