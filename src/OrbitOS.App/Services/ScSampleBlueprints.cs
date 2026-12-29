using OrbitOS.App.Settings;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Services;

/// <summary>Developer mode: a few blueprints and the missions that reward them. No network.</summary>
internal static class ScSampleBlueprints
{
    private const string Rifle = "Parallax Energy Assault Rifle", Battery = "Parallax Rifle Battery (80 Cap)", AntiumArms = "Antium Arms",
        AntiumCore = "Antium Core", AvesArms = "Aves Arms", Undersuit = "Field Recon Suit Arms";

    private static readonly string[] Foxwell = [AntiumArms, AntiumCore, Rifle, Battery];

    private static readonly ScBlueprintMission[] Missions =
    [
        new("Yellow Level Contract: Clear Shipjacking Group", "Foxwell Enforcement", ["Stanton"], "Applicant", 0, 12, false, Foxwell),
        new("Yellow Lvl. Contract: Defend Fuel Tanks", "Foxwell Enforcement", ["Stanton"], "Jr. Contractor", 350, 14, false, Foxwell),
        new("Orange Level Contract: Destroy Outlaw Threat", "Foxwell Enforcement", ["Stanton"], "Contractor", 750, 19, false, Foxwell),
        new("Red Lvl. Contract: Protect Fuel Tanks", "Foxwell Enforcement", ["Stanton"], "Sr. Contractor", 1650, 22, false, Foxwell),
        new("Data Transfer", "Bit Zeros", ["Nyx"], "Applicant", 0, 12, false, [AvesArms]),
        new("Data Transfer", "Bit Zeros", ["Stanton"], "Applicant", 0, 11, false, [AvesArms]),
        new("Legendary Info?", "Bit Zeros", ["Nyx"], "Sr. Contractor", 1650, 15, false, [AvesArms]),
    ];

    /// <summary>The choice the card starts with.</summary>
    public static List<WantedBlueprint> Wanted() => [new() { Name = Rifle }, new() { Name = AvesArms }, new() { Name = AntiumArms, Have = true }];

    /// <summary>The blueprints the sample player has.</summary>
    public static List<OwnedBlueprint> Owned()
        => [.. new[] { AntiumArms, Undersuit, "Karna Rifle", "Lawson Mining Laser", "S00 Hofstede" }.Select(n => new OwnedBlueprint { Name = n })];

    /// <summary>What the fabricator reader would ask about.</summary>
    public static IReadOnlyList<string> Seen() => ["ORC-mkX Arms Woodland", "F55 LMG Magazine (150 cap)"];

    /// <summary>Sample blueprints whose name contains <paramref name="text"/>.</summary>
    public static IReadOnlyList<ScBlueprint> Search(string text)
        => new[] { AntiumArms, AntiumCore, AvesArms, Undersuit, Rifle, Battery }
            .Where(n => n.Contains(text, StringComparison.OrdinalIgnoreCase))
            .Select(n => new ScBlueprint(n, n, n == Rifle ? "FPS weapon" : n == Battery ? "Magazine" : "Armor", MissionsFor(n).Count, n == Undersuit)).ToList();

    /// <summary>The sample missions that reward <paramref name="name"/>.</summary>
    public static IReadOnlyList<ScBlueprintMission> MissionsFor(string name) => Missions.Where(m => m.Blueprints.Contains(name)).ToList();
}
