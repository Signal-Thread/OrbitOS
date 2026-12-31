using OrbitOS.App.Settings;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Services;

/// <summary>Developer mode: a few blueprints and the missions that reward them, with the Wiki's ids so that their areas are known. No network.</summary>
internal static class ScSampleBlueprints
{
    private const string Rifle = "Parallax Energy Assault Rifle", Battery = "Parallax Rifle Battery (80 Cap)", AntiumArms = "Antium Arms",
        AntiumCore = "Antium Core", AvesArms = "Aves Arms", Undersuit = "Field Recon Suit Arms",
        Scattergun = "Dominance-1 Scattergun", Cannon = "Strife Mass Driver Cannon";

    private static readonly string[] Foxwell = [AntiumArms, AntiumCore, Rifle, Battery];

    private static readonly ScBlueprintMission[] Missions =
    [
        new("Yellow Level Contract: Clear Shipjacking Group", "Foxwell Enforcement", ["Stanton"], "Applicant", 0, 12, false, Foxwell) { Id = "b08f5fae-7dd8-4d51-a3df-ae71623d382e" },
        new("Yellow Lvl. Contract: Defend Fuel Tanks", "Foxwell Enforcement", ["Stanton"], "Jr. Contractor", 350, 14, false, Foxwell) { Id = "1e67d50d-ce82-4e46-b0f9-140b6df64fb7" },
        new("Orange Level Contract: Destroy Outlaw Threat", "Foxwell Enforcement", ["Stanton"], "Contractor", 750, 19, false, Foxwell) { Id = "30166c56-392f-4090-91ae-189a538275d5" },
        new("Red Lvl. Contract: Protect Fuel Tanks", "Foxwell Enforcement", ["Stanton"], "Sr. Contractor", 1650, 22, false, Foxwell) { Id = "7c6dd9c4-b73b-4b61-9117-c11b4c074dac" },
        new("Data Transfer", "Bit Zeros", ["Nyx"], "Applicant", 0, 12, false, [AvesArms]) { Id = "288f190b-045a-486f-b800-b88fe1a81ee9" },
        new("Data Transfer", "Bit Zeros", ["Stanton"], "Applicant", 0, 11, false, [AvesArms]) { Id = "6c88a1b4-493c-47f7-bfde-bbd7fcde8d2a" },
        new("Legendary Info?", "Bit Zeros", ["Nyx"], "Sr. Contractor", 1650, 15, false, [AvesArms]) { Id = "43a88af1-e644-480f-b0fa-928a61d3941c" },
        // One title, but another blueprint in each part of Pyro.
        new("Simple Hit", "Headhunters", ["Pyro"], "Jr. Contractor", 350, 14, false, [Scattergun]) { Id = "71f0b5a6-97cf-4e50-a62e-9ad12e4fa887" },
        new("Simple Hit", "Headhunters", ["Pyro"], "Jr. Contractor", 350, 14, false, [Cannon]) { Id = "504a89f9-d2cc-4b0b-ad9a-8725fea66412" },
    ];

    /// <summary>The choice the card starts with.</summary>
    public static List<WantedBlueprint> Wanted() => [new() { Name = Rifle }, new() { Name = AvesArms }, new() { Name = Scattergun }, new() { Name = Cannon },
        new() { Name = AntiumArms, Have = true }];

    /// <summary>The blueprints the sample player has.</summary>
    public static List<OwnedBlueprint> Owned()
        => [.. new[] { AntiumArms, Undersuit, "Karna Rifle", "Lawson Mining Laser", "S00 Hofstede" }.Select(n => new OwnedBlueprint { Name = n })];

    /// <summary>What the fabricator reader would ask about.</summary>
    public static IReadOnlyList<string> Seen() => ["ORC-mkX Arms Woodland", "F55 LMG Magazine (150 cap)"];

    /// <summary>Sample blueprints whose name contains <paramref name="text"/>.</summary>
    public static IReadOnlyList<ScBlueprint> Search(string text)
        => new[] { AntiumArms, AntiumCore, AvesArms, Undersuit, Rifle, Battery, Scattergun, Cannon }
            .Where(n => n.Contains(text, StringComparison.OrdinalIgnoreCase))
            .Select(n => new ScBlueprint(n, n, n == Rifle ? "FPS weapon" : n == Battery ? "Magazine" : n is Scattergun or Cannon ? "Ship weapon" : "Armor", MissionsFor(n).Count, n == Undersuit)).ToList();

    /// <summary>The sample missions that reward <paramref name="name"/>.</summary>
    public static IReadOnlyList<ScBlueprintMission> MissionsFor(string name) => Missions.Where(m => m.Blueprints.Contains(name)).ToList();
}
