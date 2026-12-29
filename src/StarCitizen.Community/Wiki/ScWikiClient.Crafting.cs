using System.Text.Json;
using StarCitizen.Community.Internal;

namespace StarCitizen.Community.Wiki;

// What a blueprint needs, where that is mined and what shops ask for the finished item. Shapes checked against live 5.0.0
// answers in December 2026: GET /api/blueprints/{uuid}, /api/commodities/{uuid or slug} and /api/items/{uuid}.
public sealed partial class ScWikiClient
{
    /// <summary>The materials of the blueprint with this id (<see cref="ScBlueprint.Id"/>). Null when it is not known or the service could not be reached.</summary>
    /// <exception cref="OperationCanceledException">Only when <paramref name="ct"/> itself is cancelled.</exception>
    public async Task<ScRecipe?> GetRecipeAsync(string blueprintId, CancellationToken ct = default)
    {
        if (!Guid.TryParse(blueprintId, out var id)) return null;
        var key = id.ToString("D");
        if (_recipes.TryGet(key, out var cached)) return cached;
        var (data, _) = await GetOneAsync("api/blueprints/" + key, ct).ConfigureAwait(false);
        if (data is not { } b || ParseRecipe(b) is not { } recipe) return null;
        _recipes.Set(key, recipe);
        return recipe;
    }

    /// <summary>
    /// Where a material (<see cref="ScIngredient.CommodityKey"/>) is mined or gathered. One the Wiki doesn't list has no
    /// spots. Null when the service could not be reached.
    /// </summary>
    /// <exception cref="OperationCanceledException">Only when <paramref name="ct"/> itself is cancelled.</exception>
    public async Task<ScMaterialSource?> GetMaterialSourceAsync(string commodityKey, CancellationToken ct = default)
    {
        var key = commodityKey?.Trim();
        if (string.IsNullOrEmpty(key) || key.Length > 200) return null;
        if (_sources.TryGet(key, out var cached)) return cached;
        var (data, notFound) = await GetOneAsync("api/commodities/" + Uri.EscapeDataString(key), ct).ConfigureAwait(false);
        var source = data is { } c ? ParseSource(c) : notFound ? new ScMaterialSource(key, [], []) : null;
        if (source is not null) _sources.Set(key, source);
        return source;
    }

    /// <summary>The cheapest shop for an item, as the Wiki passes on from UEX. An empty list when no shop is known; null when the service could not be reached.</summary>
    /// <exception cref="OperationCanceledException">Only when <paramref name="ct"/> itself is cancelled.</exception>
    public async Task<IReadOnlyList<ScShopOffer>?> GetShopOffersAsync(Guid itemId, CancellationToken ct = default)
    {
        var key = itemId.ToString("D");
        if (_offers.TryGet(key, out var cached)) return cached;
        var (data, notFound) = await GetOneAsync("api/items/" + key, ct).ConfigureAwait(false);
        if (data is null && !notFound) return null;
        IReadOnlyList<ScShopOffer> offers = Items(data?.Path("uex_prices", "purchase"))
            .Select(p => (Price: p.Prop("price_buy").Num(), Terminal: p.Prop("terminal_name").Str()))
            .Where(p => p is { Price: > 0, Terminal: not null })
            .Select(p => new ScShopOffer(p.Price!.Value, p.Terminal!)).OrderBy(o => o.Price).ToList();
        _offers.Set(key, offers);
        return offers;
    }

    /// <summary>The <c>data</c> object of a single-record route, and whether the service said there is no such record.</summary>
    private async Task<(JsonElement? Data, bool NotFound)> GetOneAsync(string path, CancellationToken ct)
    {
        var response = await GetAsync(new Uri(_options.BaseUrl, path), ct).ConfigureAwait(false);
        if (!response.Ok) return (null, CommunityHttp.IsNotFound(response));
        using var doc = CommunityHttp.TryParse(response.Body);
        return (doc?.RootElement.Prop("data") is { ValueKind: JsonValueKind.Object } data ? data.Clone() : null, false);
    }

    private static ScRecipe? ParseRecipe(JsonElement b)
    {
        if (b.Prop("uuid").Str() is not { } id || b.Prop("output_name").Str() is not { } name) return null;
        // "aspects" lists every slot flat, with the choice it belongs to; "ingredients" has the same materials without it.
        var ingredients = Items(b.Path("aspects", "aspects")).Select(a =>
        {
            if (a.Prop("input") is not { } input || ParseIngredient(input, "uuid") is not { } i) return null;
            var group = a.Prop("selection_group");
            return group?.Prop("required_count").Int() is { } pick && group?.Prop("option_count").Int() is { } of && pick > 0 && pick < of
                ? i with { Choice = new ScIngredientChoice(group?.Prop("key").Str() ?? "", pick, of) } : i;
        }).OfType<ScIngredient>().ToList();
        if (ingredients.Count == 0)
            ingredients = Items(b.Prop("ingredients")).Select(i => ParseIngredient(i, i.Prop("item_uuid") is null ? "resource_type_uuid" : "item_uuid")).OfType<ScIngredient>().ToList();
        if (ingredients.Count == 0) return null;
        return new ScRecipe(id, name, Id(b.Prop("output_item_uuid")), b.Prop("craft_time_seconds").Num() is > 0 and < 10_000_000 and var s ? TimeSpan.FromSeconds(s) : null, ingredients);
    }

    private static ScIngredient? ParseIngredient(JsonElement i, string idField)
    {
        if (i.Prop("name").Str() is not { } name) return null;
        var scu = i.Prop("quantity_scu").Num() is > 0 and var q ? q : (double?)null;
        var count = i.Prop("quantity").Int() is > 0 and var n ? n : (int?)null;
        if (scu is null && count is null) return null;
        var id = Id(i.Prop(idField));
        // A bulk material links to its ore, whose record has the locations. A countable one links to an item without any,
        // so its commodity is found by name.
        var ore = scu is null ? null : Id((i.Prop("web_url").Str() ?? i.Prop("link").Str())?.Split('/')[^1]);
        return new ScIngredient(name, id, scu, count, (ore ?? (scu is null ? null : id))?.ToString("D") ?? Slug(name));
    }

    private static ScMaterialSource? ParseSource(JsonElement c)
    {
        if (c.Prop("name").Str() is not { } name) return null;
        return new ScMaterialSource(name, Strings(c.Prop("methods"), e => e),
            Items(c.Prop("locations")).Select(ParseSpot).OfType<ScMiningSpot>().OrderByDescending(s => s.Score).ToList());
    }

    private static ScMiningSpot? ParseSpot(JsonElement l)
    {
        if ((l.Prop("display_name").Str() ?? l.Prop("name").Str()) is not { } place || l.Prop("system").Str() is not { } system) return null;
        double share = 0, expected = 0, min = double.MaxValue, max = 0;
        // A place can list one kind of deposit once for each of its sites; the kind counts once.
        foreach (var deposit in Items(l.Prop("resources")).GroupBy(r => r.Prop("key").Str() ?? r.Prop("label").Str() ?? "").Select(g => g.First()))
        {
            var chance = deposit.Prop("relative_probability_max").Num() ?? 0;
            if (chance <= 0) continue;
            // The same ore can be in a deposit twice, in two qualities.
            var parts = Items(deposit.Prop("materials")).Where(m => m.Prop("is_current").Flag()).ToList();
            var low = Math.Min(100, parts.Sum(m => m.Prop("min_percentage").Num() ?? 0));
            var high = Math.Min(100, parts.Sum(m => m.Prop("max_percentage").Num() ?? 0));
            share += chance;
            expected += chance * (high > 0 ? (low + high) / 200 : 0.01);
            if (high <= 0) continue;
            min = Math.Min(min, low);
            max = Math.Max(max, high);
        }
        if (share <= 0) share = l.Prop("relative_probability").Num() ?? 0;
        if (expected <= 0) expected = share * 0.01;
        var group = Math.Clamp(l.Prop("group_probability").Num() ?? 1, 0, 1);
        return new ScMiningSpot(place, system.EndsWith(" System", StringComparison.OrdinalIgnoreCase) ? system[..^7] : system,
            l.Prop("parent_name").Str(), group, Math.Clamp(share, 0, 1), max > 0 ? min : null, max > 0 ? max : null, group * expected);
    }

    private static IEnumerable<JsonElement> Items(JsonElement? array)
        => array is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray() : [];

    private static Guid? Id(JsonElement? e) => Id(e.Str());

    private static Guid? Id(string? s) => Guid.TryParse(s, out var id) ? id : null;

    /// <summary>The Wiki's address form of a name: "Saldynium (Ore)" is "saldynium-ore".</summary>
    private static string Slug(string name)
        => string.Join('-', new string(name.Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ').ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
}
