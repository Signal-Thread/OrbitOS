using System.Text.Json;
using System.Text.RegularExpressions;
using StarCitizen.Community.Internal;

namespace StarCitizen.Community.Wiki;

// Crafting blueprints and the missions that reward them. Shapes from the API's swagger.yaml, checked against live
// 5.0.0 answers in December 2026: GET /api/blueprints?filter[query]= (partial name match) and
// GET /api/missions?filter[blueprint_name]= (exact name match).
public sealed partial class ScWikiClient
{
    /// <summary>The most blueprints one search returns.</summary>
    public const int MaxBlueprints = 50;

    private const int MissionPageSize = 200, MaxMissionPages = 5;

    /// <summary>
    /// Blueprints whose crafted item's name contains <paramref name="text"/>: those a mission rewards first, then by
    /// name. At most <see cref="MaxBlueprints"/>, the ones with most missions. Null when the service could not be reached.
    /// </summary>
    /// <exception cref="OperationCanceledException">Only when <paramref name="ct"/> itself is cancelled.</exception>
    public async Task<IReadOnlyList<ScBlueprint>?> SearchBlueprintsAsync(string text, CancellationToken ct = default)
    {
        var query = text?.Trim();
        if (string.IsNullOrEmpty(query) || query.Length > 100) return [];
        if (_blueprints.TryGet(query, out var cached)) return cached;
        if (await GetDataAsync($"api/blueprints?{Param("filter[query]", query)}&{Param("page[size]", $"{MaxBlueprints}")}&sort=-unlocking_missions_count", ct).ConfigureAwait(false) is not { } page) return null;
        IReadOnlyList<ScBlueprint> found = page.Items.Select(ParseBlueprint).OfType<ScBlueprint>()
            .OrderBy(b => b.MissionCount == 0).ThenBy(b => b.Name, StringComparer.OrdinalIgnoreCase).ToList();
        _blueprints.Set(query, found);
        return found;
    }

    /// <summary>
    /// The missions that can reward the blueprint named <paramref name="blueprintName"/> (<see cref="ScBlueprint.Name"/>).
    /// Null when the service could not be reached, or stopped answering before the list was complete.
    /// </summary>
    /// <exception cref="OperationCanceledException">Only when <paramref name="ct"/> itself is cancelled.</exception>
    public async Task<IReadOnlyList<ScBlueprintMission>?> GetBlueprintMissionsAsync(string blueprintName, CancellationToken ct = default)
    {
        var name = blueprintName?.Trim();
        if (string.IsNullOrEmpty(name) || name.Length > 200) return [];
        if (_blueprintMissions.TryGet(name, out var cached)) return cached;
        var missions = new List<ScBlueprintMission>();
        for (int page = 1, last = 1; page <= last && page <= MaxMissionPages; page++)
        {
            var path = $"api/missions?{Param("filter[blueprint_name]", name)}&{Param("page[size]", $"{MissionPageSize}")}&{Param("page[number]", $"{page}")}";
            if (await GetDataAsync(path, ct).ConfigureAwait(false) is not { } answer) return null;
            missions.AddRange(answer.Items.Select(ParseBlueprintMission).OfType<ScBlueprintMission>()
                .Where(m => m.Blueprints.Contains(name, StringComparer.OrdinalIgnoreCase)));
            last = answer.LastPage;
        }
        _blueprintMissions.Set(name, missions);
        return missions;
    }

    private static string Param(string name, string value) => Uri.EscapeDataString(name) + "=" + Uri.EscapeDataString(value);

    /// <summary>One page of a list route. Null when there was no usable answer.</summary>
    private async Task<(IReadOnlyList<JsonElement> Items, int LastPage)?> GetDataAsync(string path, CancellationToken ct)
    {
        var response = await GetAsync(new Uri(_options.BaseUrl, path), ct).ConfigureAwait(false);
        if (!response.Ok) return null;
        using var doc = CommunityHttp.TryParse(response.Body);
        if (doc?.RootElement.Prop("data") is not { ValueKind: JsonValueKind.Array } data) return null;
        return (data.EnumerateArray().Select(e => e.Clone()).ToList(), doc.RootElement.Path("meta", "last_page").Int() ?? 1);
    }

    private static ScBlueprint? ParseBlueprint(JsonElement b)
    {
        if (b.Prop("uuid").Str() is not { } id || (b.Prop("output_name").Str() ?? b.Path("output", "name").Str()) is not { } name) return null;
        return new ScBlueprint(id, name, b.Path("output", "type_label").Str(), b.Prop("unlocking_missions_count").Int() ?? 0,
            b.Prop("is_available_by_default").Flag());
    }

    private static ScBlueprintMission? ParseBlueprintMission(JsonElement m)
    {
        if (m.Prop("title").Str() is not { } title || m.Prop("not_for_release").Flag() || m.Prop("work_in_progress").Flag()) return null;
        // Some givers are a bare placeholder that the game fills in: "~mission(Contractor|SalvageContractorFrom)".
        var giver = m.Prop("mission_giver").Str() is { } g && !Placeholder().IsMatch(g) ? g : m.Path("faction", "name").Str();
        return new ScBlueprintMission(Placeholder().Replace(title, "…"), giver, Strings(m.Prop("star_systems"), e => e),
            m.Path("min_standing", "name").Str(), m.Path("min_standing", "min_reputation").Int(),
            m.Prop("time_to_complete_minutes").Num() is > 0 and var minutes ? minutes : null, m.Prop("illegal").Flag(),
            Strings(m.Prop("blueprints"), e => e?.Prop("name"))) { Id = m.Prop("uuid").Str() ?? "" };
    }

    private static List<string> Strings(JsonElement? array, Func<JsonElement?, JsonElement?> pick)
        => array is { ValueKind: JsonValueKind.Array } a ? a.EnumerateArray().Select(e => pick(e).Str()).OfType<string>().ToList() : [];

    [GeneratedRegex(@"~mission\([^)]*\)", RegexOptions.IgnoreCase)]
    private static partial Regex Placeholder();
}
