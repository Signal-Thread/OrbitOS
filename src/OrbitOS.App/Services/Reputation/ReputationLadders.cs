using System.Text.Json;
using OrbitOS.App.Services.Blueprints;

namespace OrbitOS.App.Services.Reputation;

/// <summary>One rank, and the points it starts at.</summary>
public readonly record struct ReputationRank(string Name, int From);

/// <summary>
/// The factions and ladders of ranks the Star Citizen Wiki knows, shipped with the app (<c>Assets/reputation-ladders.json</c>,
/// made by <c>tools/update-reputation-ladders.py</c>). The game has more ladders than these, so a page that fits none can
/// still be right; only the points are not known then.
/// </summary>
public sealed class ReputationLadders
{
    private static readonly Lazy<ReputationLadders> Shipped = new(() =>
    {
        using var stream = typeof(ReputationLadders).Assembly.GetManifestResourceStream("OrbitOS.App.reputation-ladders.json")
            ?? throw new InvalidOperationException("The reputation ladders are missing from the build.");
        using var doc = JsonDocument.Parse(stream);
        return new ReputationLadders(
            doc.RootElement.GetProperty("factions").EnumerateArray().Select(f => f.GetString()!).ToList(),
            doc.RootElement.GetProperty("ladders").EnumerateObject()
                .Select(l => l.Value.EnumerateArray().Select(r => new ReputationRank(r[0].GetString()!, r[1].GetInt32())).ToArray()).ToList());
    });

    private readonly IReadOnlyList<string> _factions;
    private readonly IReadOnlyList<ReputationRank[]> _ladders;

    private ReputationLadders(IReadOnlyList<string> factions, IReadOnlyList<ReputationRank[]> ladders)
        => (_factions, _ladders) = (factions, ladders);

    /// <summary>The list that ships with this version.</summary>
    public static ReputationLadders Default => Shipped.Value;

    /// <summary>The faction a heading stands for, as the Wiki writes it; null when it is not in the list.</summary>
    public string? Faction(string read) => _factions.FirstOrDefault(f => SameText(f, read));

    /// <summary>
    /// The ladder whose ranks are exactly those on the page, in the same order; null when none is. Each rank is given as
    /// the texts it may be, because the page writes what a rank unlocks right below its name.
    /// </summary>
    public IReadOnlyList<ReputationRank>? Ladder(IReadOnlyList<IReadOnlyList<string>> ranks)
        => _ladders.FirstOrDefault(l => l.Length == ranks.Count && l.Zip(ranks).All(x => x.Second.Any(t => SameText(x.First.Name, t))));

    /// <summary>The same but for a letter misread. Short ones must be the same: "Rank I" is not "Rank V".</summary>
    private static bool SameText(string name, string read)
    {
        string a = BlueprintCatalog.Plain(name), b = BlueprintCatalog.Plain(read);
        return a == b || a.Length >= 8 && !a.Any(char.IsAsciiDigit) && Math.Abs(a.Length - b.Length) <= 1 && BlueprintCatalog.Distance(a, b) <= 1;
    }
}
