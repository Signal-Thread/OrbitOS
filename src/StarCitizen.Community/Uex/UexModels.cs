namespace StarCitizen.Community.Uex;

/// <summary>
/// One commodity's price at one terminal, as UEX's <c>commodities_prices</c>, <c>commodities_prices_all</c>
/// and <c>commodities_raw_prices</c> report it. Prices are aUEC per SCU; 0 means "not bought/sold here".
/// Location names are null where the endpoint does not carry them (<c>commodities_prices_all</c> has none).
/// </summary>
/// <param name="IdCommodity">UEX commodity id.</param>
/// <param name="CommodityName">Commodity name, e.g. "Laranite".</param>
/// <param name="CommodityCode">UEX commodity code, e.g. "LARA".</param>
/// <param name="IdTerminal">UEX terminal id.</param>
/// <param name="TerminalName">Terminal name, e.g. "Admin - ARC-L1".</param>
/// <param name="TerminalCode">UEX terminal code.</param>
/// <param name="StarSystemName">Star system, e.g. "Stanton", when the endpoint gives it.</param>
/// <param name="LocationName">The most specific place the endpoint names (station, city, outpost, moon or planet).</param>
/// <param name="PriceBuy">What the terminal sells it to you for (aUEC/SCU); 0 when it does not sell it.</param>
/// <param name="PriceSell">What the terminal pays you (aUEC/SCU); 0 when it does not buy it.</param>
/// <param name="ScuBuy">Last reported SCU available to buy, when reported.</param>
/// <param name="ScuSellStock">Last reported SCU already in the terminal's stock (sell side), when reported.</param>
/// <param name="ScuSell">Last reported SCU the terminal will take (sell side demand), when reported.</param>
/// <param name="DateModified">When UEX last updated the row, when given.</param>
public sealed record UexCommodityPrice(
    int IdCommodity,
    string CommodityName,
    string? CommodityCode,
    int IdTerminal,
    string TerminalName,
    string? TerminalCode,
    string? StarSystemName,
    string? LocationName,
    double PriceBuy,
    double PriceSell,
    double? ScuBuy,
    double? ScuSellStock,
    double? ScuSell,
    DateTimeOffset? DateModified)
{
    /// <summary>Reported stock level where you buy, UEX's <c>commodities_status</c> code: 1 (out of stock) to 7 (full); null when not reported.</summary>
    public int? StatusBuy { get; init; }

    /// <summary>Reported stock level where you sell: 1 (empty, so it wants more) to 7 (full, no demand); null when not reported.</summary>
    public int? StatusSell { get; init; }

    /// <summary>
    /// The last report found nothing to buy. A 0 in <see cref="ScuBuy"/> alone does not say so: UEX also writes 0
    /// when nobody reported an amount.
    /// </summary>
    public bool IsSoldOut => StatusBuy == 1;

    /// <summary>The last report found the terminal full: it takes no more of this.</summary>
    public bool HasNoDemand => StatusSell == 7 && ScuSell is not > 0;
}

/// <summary>How much more or less of a raw commodity one refinery gives, from the <c>refineries_yields</c> endpoint.</summary>
/// <param name="CommodityName">Raw commodity name, e.g. "Gold (Ore)".</param>
/// <param name="TerminalName">Refinery terminal name.</param>
/// <param name="StarSystemName">Star system, when given.</param>
/// <param name="LocationName">The most specific place named (station, city, outpost, moon or planet).</param>
/// <param name="BonusPercent">Yield bonus in percent; negative is a penalty.</param>
public sealed record UexRefineryYield(
    string CommodityName,
    string TerminalName,
    string? StarSystemName,
    string? LocationName,
    double BonusPercent);

/// <summary>A UEX terminal (a trade/refinery/shop kiosk at a location), from the <c>terminals</c> endpoint.</summary>
/// <param name="Id">UEX terminal id.</param>
/// <param name="Name">Terminal name.</param>
/// <param name="Nickname">Short display name, when set.</param>
/// <param name="Code">UEX terminal code.</param>
/// <param name="Type">Terminal type: commodity, item, commodity_raw, vehicle_buy, vehicle_rent, fuel, refinery_audit.</param>
/// <param name="StarSystemName">Star system.</param>
/// <param name="PlanetName">Planet, when any.</param>
/// <param name="MoonName">Moon, when any.</param>
/// <param name="SpaceStationName">Space station, when any.</param>
/// <param name="CityName">City, when any.</param>
/// <param name="OutpostName">Outpost, when any.</param>
/// <param name="IsRefinery">Whether it is a refinery.</param>
/// <param name="HasLoadingDock">Whether it has a loading dock.</param>
/// <param name="MaxContainerSize">Largest cargo container (SCU) the terminal handles, when known.</param>
public sealed record UexTerminal(
    int Id,
    string Name,
    string? Nickname,
    string? Code,
    string? Type,
    string? StarSystemName,
    string? PlanetName,
    string? MoonName,
    string? SpaceStationName,
    string? CityName,
    string? OutpostName,
    bool IsRefinery,
    bool HasLoadingDock,
    int? MaxContainerSize)
{
    /// <summary>False when UEX marks the terminal as not available in the live game; true when it says nothing.</summary>
    public bool IsAvailable { get; init; } = true;

    /// <summary>UEX id of the space station it is at, when any.</summary>
    public int? IdSpaceStation { get; init; }

    /// <summary>UEX id of the city it is at, when any.</summary>
    public int? IdCity { get; init; }

    /// <summary>UEX id of the outpost it is at, when any.</summary>
    public int? IdOutpost { get; init; }

    /// <summary>
    /// Whether its place is an armistice zone (no weapons). Null when unknown: the <c>terminals</c> endpoint does not
    /// say, so fill it in with <see cref="UexPlace.MarkArmistice"/>.
    /// </summary>
    public bool? IsArmistice { get; init; }

    /// <summary>The station, city or outpost it is at, else its own name.</summary>
    public string PlaceName => SpaceStationName ?? CityName ?? OutpostName ?? Name;

    /// <summary>The moon or planet it is at, else the star system; null when none is known.</summary>
    public string? BodyName => MoonName ?? PlanetName ?? StarSystemName;
}

/// <summary>What kind of place a <see cref="UexPlace"/> is. Each kind has its own ids.</summary>
public enum UexPlaceKind
{
    /// <summary>From <c>space_stations</c>.</summary>
    SpaceStation,
    /// <summary>From <c>cities</c>.</summary>
    City,
    /// <summary>From <c>outposts</c>.</summary>
    Outpost,
}

/// <summary>A station, city or outpost, from the <c>space_stations</c>, <c>cities</c> and <c>outposts</c> endpoints.</summary>
/// <param name="Kind">Which list it is from.</param>
/// <param name="Id">UEX id, unique within <paramref name="Kind"/>.</param>
/// <param name="Name">Name, e.g. "Everus Harbor".</param>
/// <param name="IsArmistice">Whether UEX marks it as an armistice zone; null when it does not say.</param>
public sealed record UexPlace(UexPlaceKind Kind, int Id, string Name, bool? IsArmistice)
{
    /// <summary>
    /// The terminals with <see cref="UexTerminal.IsArmistice"/> filled in from the place each one is at. It stays
    /// null for a terminal whose place is not in <paramref name="places"/>.
    /// </summary>
    public static IReadOnlyList<UexTerminal> MarkArmistice(IEnumerable<UexTerminal> terminals, IEnumerable<UexPlace> places)
    {
        ArgumentNullException.ThrowIfNull(terminals);
        ArgumentNullException.ThrowIfNull(places);
        var known = places.GroupBy(p => (p.Kind, p.Id)).ToDictionary(g => g.Key, g => g.First().IsArmistice);
        return terminals.Select(t => t with { IsArmistice = Find(t) }).ToList();

        // The same order as PlaceName: a station over a city belongs to itself, not to the city.
        bool? Find(UexTerminal t)
            => t.IdSpaceStation is { } s ? known.GetValueOrDefault((UexPlaceKind.SpaceStation, s))
                : t.IdCity is { } c ? known.GetValueOrDefault((UexPlaceKind.City, c))
                : t.IdOutpost is { } o ? known.GetValueOrDefault((UexPlaceKind.Outpost, o))
                : null;
    }
}

/// <summary>A commodity as UEX's <c>commodities</c> endpoint describes it (used to tell raw ore from refined).</summary>
/// <param name="Id">UEX commodity id.</param>
/// <param name="Name">Name, e.g. "Quantanium".</param>
/// <param name="Code">UEX code.</param>
/// <param name="Kind">UEX kind (free text, e.g. "Metal", "Mineral"), when given.</param>
/// <param name="IsRaw">Raw (unrefined) form.</param>
/// <param name="IsRefined">Refined form.</param>
/// <param name="IsMineral">A mineral.</param>
/// <param name="IsIllegal">Restricted in some jurisdictions.</param>
/// <param name="IsBuyable">Can be bought somewhere.</param>
/// <param name="IsSellable">Can be sold somewhere.</param>
public sealed record UexCommodity(
    int Id,
    string Name,
    string? Code,
    string? Kind,
    bool IsRaw,
    bool IsRefined,
    bool IsMineral,
    bool IsIllegal,
    bool IsBuyable,
    bool IsSellable)
{
    /// <summary>The game's id for it (<c>uuid</c>). UEX leaves it empty for most commodities.</summary>
    public Guid? GameId { get; init; }
}

/// <summary>What players on the UEX marketplace ask or offer for an item of one quality, averaged by UEX.</summary>
/// <param name="IdItem">UEX item id.</param>
/// <param name="ItemName">The item's or material's name.</param>
/// <param name="GameId">The game's id for it; UEX leaves it out for most materials.</param>
/// <param name="QualityTier">0 (no quality given) to 7; see <see cref="QualityName"/>.</param>
/// <param name="Selling">True for what sellers ask, false for what buyers offer.</param>
/// <param name="Unit">What the price is for: "unit", "scu", "cscu", "box"...</param>
/// <param name="Price">The average price in aUEC per <paramref name="Unit"/>.</param>
/// <param name="Listings">How many listings are open now; 0 when the average is from past ones.</param>
public sealed record UexMarketPrice(int IdItem, string ItemName, Guid? GameId, int QualityTier, bool Selling, string Unit, double Price, int Listings)
{
    /// <summary>The highest <see cref="QualityTier"/>.</summary>
    public const int TopTier = 7;

    /// <summary>The quality a tier stands for, "800–899"; "" for tier 0, which has none given.</summary>
    public static string QualityName(int tier) => tier switch
    {
        1 => "1–499", 2 => "500–599", 3 => "600–699", 4 => "700–799", 5 => "800–899", 6 => "900–949", 7 => "950–1000", _ => "",
    };
}

/// <summary>One purchase or sale for a player's own UEX trade log.</summary>
/// <param name="IdTerminal">UEX terminal id.</param>
/// <param name="IdCommodity">UEX commodity id.</param>
/// <param name="Selling">True for a sale, false for a purchase.</param>
/// <param name="Scu">Whole SCU traded.</param>
/// <param name="PricePerScu">aUEC per SCU.</param>
public sealed record UexUserTrade(int IdTerminal, int IdCommodity, bool Selling, int Scu, decimal PricePerScu);

/// <summary>What UEX said to <see cref="UexClient.AddUserTradeAsync"/>.</summary>
/// <param name="Ok">UEX accepted the trade.</param>
/// <param name="HttpStatus">The HTTP status, or 0 when no answer arrived.</param>
/// <param name="Status">UEX's own status word, e.g. "ok" or "user_not_verified", when it gave one.</param>
public sealed record UexTradeResult(bool Ok, int HttpStatus, string? Status)
{
    /// <summary>
    /// False when UEX may or may not have saved the trade: no answer arrived, its server failed, or it reported
    /// success with an answer that could not be read.
    /// </summary>
    public bool Answered => HttpStatus is >= 300 and < 500 || (HttpStatus is >= 200 and < 300 && Status is not null);
}

/// <summary>A ranked buy→sell pair from <see cref="UexTradeAdvisor.BestRoutes"/>.</summary>
/// <param name="CommodityName">What to carry.</param>
/// <param name="BuyTerminal">Where to buy it.</param>
/// <param name="BuyPrice">Buy price, aUEC/SCU.</param>
/// <param name="SellTerminal">Where to sell it.</param>
/// <param name="SellPrice">Sell price, aUEC/SCU.</param>
/// <param name="Scu">SCU to carry: limited by the hold, the budget and any reported stock/demand.</param>
/// <param name="Investment">aUEC spent buying <paramref name="Scu"/>.</param>
/// <param name="Profit">aUEC profit for the run.</param>
public sealed record UexTradeRoute(
    string CommodityName,
    UexCommodityPrice BuyTerminal,
    double BuyPrice,
    UexCommodityPrice SellTerminal,
    double SellPrice,
    int Scu,
    double Investment,
    double Profit)
{
    /// <summary>Profit per SCU carried.</summary>
    public double MarginPerScu => SellPrice - BuyPrice;
}

/// <summary>A place to sell ore, from <see cref="UexTradeAdvisor.BestOreSellTerminals"/>.</summary>
/// <param name="Price">The underlying price row (terminal, location, commodity).</param>
/// <param name="PricePerScu">What the terminal pays, aUEC/SCU.</param>
/// <param name="Value">Value of the given SCU at this price, when an amount was given.</param>
public sealed record UexOreSale(UexCommodityPrice Price, double PricePerScu, double? Value);
