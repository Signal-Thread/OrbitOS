using System.Text.RegularExpressions;
using OrbitOS.App.Services;
using OrbitOS.App.Telemetry;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;
using StarCitizen.Community.Uex;

namespace OrbitOS.App.ViewModels;

// Feeds the Trade routes card (ScTradeRoutesViewModel): where the player is, their hold and balance, and UEX's lists, or
// the sample market in developer mode.
public sealed partial class StarCitizenViewModel
{
    private IReadOnlyList<string> _tradeLocation = [];

    /// <summary>Trade routes that loop.</summary>
    public ScTradeRoutesViewModel TradeRoutes { get; private set; } = null!;

    private void InitTradeRoutes(Action? saveSettings) => TradeRoutes = new ScTradeRoutesViewModel(
        new ScTradeRouteLookups(
            ct => OnSample ? Task.FromResult(ScSampleTradeMarket.Prices) : Community.Uex.GetAllCommodityPricesAsync(ct),
            ct => OnSample ? Task.FromResult(ScSampleTradeMarket.Terminals) : Community.Uex.GetTerminalsAsync(ct: ct),
            async (terminals, ct) => OnSample ? terminals   // marked already
                : await Community.Uex.GetPlacesAsync(ct).ConfigureAwait(true) is { Count: > 0 } places ? UexPlace.MarkArmistice(terminals, places) : null,
            async ct => OnSample ? new HashSet<int>()
                : await Community.Uex.GetCommoditiesAsync(ct).ConfigureAwait(true) is { Count: > 0 } goods ? goods.Where(c => c.IsIllegal).Select(c => c.Id).ToHashSet() : null),
        _lookups,
        _settings().TradeArmisticeOnly,
        on =>
        {
            if (_settings().TradeArmisticeOnly == on) return;
            _settings().TradeArmisticeOnly = on;
            saveSettings?.Invoke();
        },
        () => _usage?.Count(UsageMetrics.TradeRoute),
        () => Clock());

    /// <summary>Tells the cards where the player is, and the route card what they can carry and spend.</summary>
    private void FollowTrade(ScTelemetrySnapshot? snap)
    {
        _tradeLocation = PlaceIn(snap) ?? (_session.Location is { } code ? TradeLocation(code) : []);
        Crafting.Follow(SystemOf(_tradeLocation));
        Blueprints.Follow(_tradeLocation);

        // Out of the ship (at a trade terminal, say) the last ship's hold still counts.
        int? cargo = Specs.Ship is null && !OnSample ? null
            : Specs.Specs?.CargoScu is > 0 and var scu ? (int)scu : OnSample ? ScSampleTradeMarket.CargoScu : 0;
        TradeRoutes.Follow(_tradeLocation, cargo, snap?.Actor?.KnownBalance is > 0 ? snap.Actor.Balance : null);
    }

    /// <summary>Where a telemetry frame puts the player, outermost first, or null when it doesn't say.</summary>
    private static IReadOnlyList<string>? PlaceIn(ScTelemetrySnapshot? snap)
        => snap?.Actor?.Location is { Hierarchy.Count: > 0 } loc ? loc.Hierarchy.Select(h => h.Name).ToList() : null;

    /// <summary>
    /// Where a <c>Game.log</c> location code puts the player, outermost first. Codes such as <c>RR_P3_LEO</c> don't
    /// start with the star system, which the planner needs to stay in it, so it is worked out here when the code tells.
    /// </summary>
    internal static IReadOnlyList<string> TradeLocation(string code)
    {
        var name = ScNames.Location(code);
        if (name.Length == 0) return [];
        var systems = SystemInCode.Matches(code).Select(m => m.Value).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var system = systems.Count switch
        {
            1 => systems[0],
            > 1 => null,   // a jump point names both of its ends
            _ when PyroRestStop.IsMatch(code) => "Pyro",
            _ when StantonRestStop.IsMatch(code) => "Stanton",
            _ => null,
        };
        return system is null ? [name] : [system, name];
    }

    private static readonly Regex SystemInCode = new("Stanton|Pyro|Nyx", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex PyroRestStop = new(@"^RR_P\d", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
    private static readonly Regex StantonRestStop = new("^RR_(HUR|CRU|ARC|MIC)_", RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);
}
