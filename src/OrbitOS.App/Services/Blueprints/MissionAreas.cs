using System.Text.Json;
using System.Text.RegularExpressions;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Services.Blueprints;

/// <summary>
/// Where missions are offered, more closely than the star system: Pyro, for one, is split into four areas with missions of
/// their own. Shipped with the app (<c>Assets/mission-areas.json</c>, made by <c>tools/update-mission-areas.py</c>), as the
/// Wiki tells it for one mission at a time. The player's location is only compared with it on this PC.
/// </summary>
public sealed partial class MissionAreas
{
    /// <summary>How many places of one star system are named.</summary>
    private const int MaxNamed = 5;

    private static readonly Lazy<MissionAreas> Shipped = new(() =>
    {
        using var stream = typeof(MissionAreas).Assembly.GetManifestResourceStream("OrbitOS.App.mission-areas.json")
            ?? throw new InvalidOperationException("The mission areas are missing from the build.");
        using var reader = new StreamReader(stream);
        return Parse(reader.ReadToEnd());
    });

    // Star system → its planets, counted from the star.
    private readonly Dictionary<string, List<string>> _planets;
    private readonly Dictionary<string, List<Part>> _missions;
    // Every place any mission names.
    private readonly HashSet<string> _known;

    private MissionAreas(Dictionary<string, List<string>> planets, Dictionary<string, List<Part>> missions)
    {
        (_planets, _missions) = (planets, missions);
        _known = missions.Values.SelectMany(parts => parts).SelectMany(p => p.All).ToHashSet();
    }

    /// <summary>The list that ships with this version.</summary>
    public static MissionAreas Default => Shipped.Value;

    /// <summary>Reads a list in the format of <c>tools/update-mission-areas.py</c>.</summary>
    public static MissionAreas Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var planets = doc.RootElement.GetProperty("systems").EnumerateObject().ToDictionary(s => s.Name, s => Names(s.Value), StringComparer.OrdinalIgnoreCase);
        var areas = doc.RootElement.GetProperty("areas").EnumerateArray().Select(a => a.EnumerateObject().Select(s =>
        {
            var near = Names(s.Value.GetProperty("near"));
            var also = s.Value.TryGetProperty("also", out var more) ? Names(more) : [];
            return new Part(s.Name, near, near.Concat(also).Select(BlueprintCatalog.Plain).ToHashSet());
        }).ToList()).ToList();
        return new(planets, doc.RootElement.GetProperty("missions").EnumerateObject()
            .ToDictionary(m => m.Name, m => areas[m.Value.GetInt32()], StringComparer.OrdinalIgnoreCase));

        static List<string> Names(JsonElement array) => array.EnumerateArray().Select(n => n.GetString()!).ToList();
    }

    /// <summary>
    /// Whether <paramref name="mission"/> is offered where the player is. False when the list doesn't have the mission, or
    /// the location says too little.
    /// </summary>
    /// <param name="mission">The mission.</param>
    /// <param name="location">Where the player is, outermost first: display names, or a <c>Game.log</c> code with spaces.</param>
    public bool IsOfferedAt(ScBlueprintMission mission, IReadOnlyList<string> location)
    {
        if (location.Count == 0 || !_missions.TryGetValue(mission.Id, out var parts)) return false;
        var system = Trim(location[0]);
        // The innermost place that is known decides: a Lagrange point can belong to another area than its planet.
        var here = location.Skip(1).Reverse().Select(l => Places(system, l)).FirstOrDefault(names => names.Any(_known.Contains)) ?? [];
        return parts.Any(p => p.System.Equals(system, StringComparison.OrdinalIgnoreCase)
            && (IsWhole(p.System, p.Near) || here.Any(p.All.Contains)));
    }

    /// <summary>One line on where these variants of a mission are offered.</summary>
    /// <param name="variants">The variants.</param>
    /// <param name="here">The player is at such a place.</param>
    public string Describe(IReadOnlyCollection<ScBlueprintMission> variants, bool here)
    {
        var known = variants.SelectMany(m => _missions.GetValueOrDefault(m.Id) ?? [])
            .GroupBy(p => p.System, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.SelectMany(p => p.Near).Distinct().ToList(), StringComparer.OrdinalIgnoreCase);
        var near = false;
        var texts = new List<string>();
        foreach (var system in known.Keys.Concat(variants.SelectMany(m => m.StarSystems)).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase))
        {
            if (!known.TryGetValue(system, out var places)) texts.Add(system);
            else if (IsWhole(system, places)) texts.Add("all of " + system);
            else
            {
                near = true;
                var more = places.Count - MaxNamed;
                texts.Add(string.Join(", ", places.Take(MaxNamed)) + (more > 0 ? $" and {more} more" : "") + $" ({system})");
            }
        }
        return texts.Count == 0 ? "Where it is offered is not known"
            : (here ? "Offered here: " : near ? "Offered near: " : "Offered in: ") + string.Join(near ? "; " : ", ", texts);
    }

    private bool IsWhole(string system, IEnumerable<string> places) => _planets.TryGetValue(system, out var all) && !all.Except(places).Any();

    /// <summary>What a name or code can be called in the list: itself, and the Lagrange point or else the planet in it.</summary>
    private List<string> Places(string system, string name)
    {
        var names = new List<string> { BlueprintCatalog.Plain(name) };
        name = name.Replace('_', ' ');   // telemetry without a display name gives the code as it is
        // "RR P3 L1" and "rs ext pyro3 l1" are at "PYR3 L1"; "HUR-L1 Green Glade Station" and "Stanton1 L1" at "HUR L1".
        if (Lagrange().Match(name) is { Success: true } point)
        {
            var body = point.Groups["n"].Success ? "PYR" + point.Groups["n"].Value
                : point.Groups["s"].Success ? StantonCodes[point.Groups["s"].Value[0] - '1']
                : point.Groups["p"].Value.ToUpperInvariant();
            names.Add(body + "L" + point.Groups["l"].Value);
            return names;   // not at the planet
        }
        // "Stanton ArcCorp"
        if (name.StartsWith(system + " ", StringComparison.OrdinalIgnoreCase)) names.Add(BlueprintCatalog.Plain(name[(system.Length + 1)..]));
        // "RR P3 LEO", "Pyro5a Outpost …", "Stanton4a Shubin …", "RR HUR LEO"
        var number = PlanetNumber().Match(name) is { Success: true } planet ? planet.Groups["n"].Value[0] - '0'
            : LowOrbit().Match(name) is { Success: true } orbit ? Array.IndexOf(StantonCodes, orbit.Groups["p"].Value.ToUpperInvariant()) + 1 : 0;
        if (number > 0 && _planets.TryGetValue(system, out var planets) && number <= planets.Count)
            names.Add(BlueprintCatalog.Plain(planets[number - 1]));
        return names;
    }

    private static readonly string[] StantonCodes = ["HUR", "CRU", "ARC", "MIC"];

    private static string Trim(string system) => system.EndsWith(" System", StringComparison.OrdinalIgnoreCase) ? system[..^7] : system;

    [GeneratedRegex(@"\b(?:RR P(?<n>\d)|PYRO?(?<n>\d)|Stanton(?<s>[1-4])|(?<p>HUR|CRU|ARC|MIC))[- ]L(?<l>\d)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Lagrange();

    [GeneratedRegex(@"^(?:RR P(?<n>\d) LEO\b|(?:Outpost OLP )?(?:Pyro|Stanton)(?<n>\d))", RegexOptions.IgnoreCase)]
    private static partial Regex PlanetNumber();

    [GeneratedRegex(@"^RR (?<p>HUR|CRU|ARC|MIC) LEO\b", RegexOptions.IgnoreCase)]
    private static partial Regex LowOrbit();

    /// <summary>The part of an area in one star system.</summary>
    /// <param name="System">The star system.</param>
    /// <param name="Near">The places worth naming; every planet when it is the whole system.</param>
    /// <param name="All">Those and the smaller ones, as <see cref="BlueprintCatalog.Plain"/> writes them.</param>
    private sealed record Part(string System, List<string> Near, HashSet<string> All);
}
