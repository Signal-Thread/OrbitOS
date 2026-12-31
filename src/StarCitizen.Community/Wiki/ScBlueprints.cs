namespace StarCitizen.Community.Wiki;

/// <summary>A crafting blueprint, named after the item it makes.</summary>
/// <param name="Id">The Wiki's id for the blueprint.</param>
/// <param name="Name">The crafted item's display name, which is also how Game.log names a received blueprint.</param>
/// <param name="Type">What kind of item it is ("Arms (Armor)"), when known.</param>
/// <param name="MissionCount">How many missions can reward it.</param>
/// <param name="IsDefault">Every player has it from the start.</param>
public sealed record ScBlueprint(string Id, string Name, string? Type, int MissionCount, bool IsDefault);

/// <summary>A mission that can reward blueprints.</summary>
/// <param name="Title">The contract's title as the game shows it; "…" stands where the game fills in a name.</param>
/// <param name="Giver">Who offers it, or null when the Wiki doesn't say.</param>
/// <param name="StarSystems">The star systems it is offered in.</param>
/// <param name="MinStanding">The lowest standing with the giver that gets the contract ("Jr. Contractor").</param>
/// <param name="MinReputation">The reputation points of <paramref name="MinStanding"/>.</param>
/// <param name="Minutes">The Wiki's estimate of how long it takes.</param>
/// <param name="Illegal">Doing it is a crime.</param>
/// <param name="Blueprints">The names of all blueprints it can reward.</param>
public sealed record ScBlueprintMission(string Title, string? Giver, IReadOnlyList<string> StarSystems, string? MinStanding,
    int? MinReputation, double? Minutes, bool Illegal, IReadOnlyList<string> Blueprints)
{
    /// <summary>The Wiki's id for the mission, or "".</summary>
    public string Id { get; init; } = "";
}
