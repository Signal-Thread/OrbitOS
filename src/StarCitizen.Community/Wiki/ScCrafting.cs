namespace StarCitizen.Community.Wiki;

/// <summary>What a blueprint needs to make its item.</summary>
/// <param name="Id">The Wiki's id for the blueprint.</param>
/// <param name="Name">The crafted item's display name.</param>
/// <param name="ItemId">The game's id for the crafted item, when known.</param>
/// <param name="CraftTime">How long the fabricator takes, when known.</param>
/// <param name="Ingredients">The materials, in the fabricator's order.</param>
public sealed record ScRecipe(string Id, string Name, Guid? ItemId, TimeSpan? CraftTime, IReadOnlyList<ScIngredient> Ingredients);

/// <summary>One material of a <see cref="ScRecipe"/>. Bulk materials have <paramref name="Scu"/>, countable ones <paramref name="Count"/>.</summary>
/// <param name="Name">The material's name, "Agricium".</param>
/// <param name="GameId">The game's id for it: for a bulk material the <c>resourceGUID</c> Game.log writes for trades.</param>
/// <param name="Scu">How much is needed, in SCU.</param>
/// <param name="Count">How many are needed.</param>
/// <param name="CommodityKey">What <see cref="ScWikiClient.GetMaterialSourceAsync"/> takes to find where it is mined: the ore's id, or a name.</param>
public sealed record ScIngredient(string Name, Guid? GameId, double? Scu, int? Count, string CommodityKey)
{
    /// <summary>Set when the player chooses among several materials: this one is an option of that choice.</summary>
    public ScIngredientChoice? Choice { get; init; }
}

/// <summary>A choice among materials: <paramref name="Pick"/> of the <paramref name="Of"/> ingredients with the same <paramref name="Key"/> are needed.</summary>
public sealed record ScIngredientChoice(string Key, int Pick, int Of);

/// <summary>Where a material is found.</summary>
/// <param name="Name">The material as the Wiki names it, usually the unrefined form: "Agricium (Ore)".</param>
/// <param name="Methods">How it is gathered: "Ship", "FPS", "Ground Vehicle", "Harvestable".</param>
/// <param name="Spots">The places; empty when none is known.</param>
public sealed record ScMaterialSource(string Name, IReadOnlyList<string> Methods, IReadOnlyList<ScMiningSpot> Spots);

/// <summary>One place where a material is found.</summary>
/// <param name="Place">"Yela", "ARC L5", "Glaciem Ring".</param>
/// <param name="System">The star system, "Stanton".</param>
/// <param name="Parent">What the place orbits or stands on, when known.</param>
/// <param name="GroupChance">The chance, 0 to 1, that this kind of deposit appears there at all.</param>
/// <param name="Share">The share, 0 to 1, of those deposits that hold the material.</param>
/// <param name="MinContent">The least of it in such a deposit, in percent; null when unknown.</param>
/// <param name="MaxContent">The most of it in such a deposit, in percent; null when unknown.</param>
/// <param name="Score">How much of it an average deposit there holds, for comparing places for the same material.</param>
public sealed record ScMiningSpot(string Place, string System, string? Parent, double GroupChance, double Share,
    double? MinContent, double? MaxContent, double Score);

/// <summary>A shop that sells an item.</summary>
/// <param name="Price">Price in aUEC.</param>
/// <param name="Terminal">The shop's name.</param>
public sealed record ScShopOffer(double Price, string Terminal);
