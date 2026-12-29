using System.Globalization;
using System.Text.Json;
using StarCitizen.Community.Internal;

namespace StarCitizen.Community.Uex;

/// <summary>Settings for <see cref="UexClient"/>. The defaults suit the public service.</summary>
public sealed record UexClientOptions
{
    /// <summary>API 2.0 root; resources are appended (<c>commodities_prices</c>, <c>terminals</c>, ...).</summary>
    public Uri BaseUrl { get; init; } = new("https://api.uexcorp.uk/2.0/");

    /// <summary>
    /// How long price lists are kept in memory. UEX itself refreshes prices hourly and caches them for 30 minutes
    /// server-side, so 10 minutes costs nothing in freshness and keeps well inside the rate limit.
    /// </summary>
    public TimeSpan PriceCacheDuration { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>How long terminal and commodity lists are kept (they change with game patches).</summary>
    public TimeSpan ReferenceCacheDuration { get; init; } = TimeSpan.FromHours(6);

    /// <summary>How long player marketplace averages are kept; UEX itself works them out once an hour.</summary>
    public TimeSpan MarketCacheDuration { get; init; } = TimeSpan.FromHours(1);

    /// <summary>Per-request timeout.</summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Largest response body accepted (<c>commodities_prices_all</c> is a few MB).</summary>
    public long MaxResponseBytes { get; init; } = 32 * 1024 * 1024;

    /// <summary>User-Agent sent with every request. Deliberately carries no user or machine details.</summary>
    public string UserAgent { get; init; } = "OrbitOS";

    /// <summary>Clock for the cache (tests substitute a fake one).</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}

/// <summary>
/// Client for the UEX Corp API 2.0 (<c>api.uexcorp.uk/2.0</c>): commodity prices, raw (ore) prices, terminals and
/// commodities, all read-only, plus <see cref="AddUserTradeAsync"/>, which writes to a player's own trade log. Never throws for network, HTTP or JSON problems: failures come back as empty
/// lists. Successful responses are cached in memory per URL. One instance is safe to share.
/// </summary>
/// <remarks>
/// The read endpoints used here are documented with no authorization requirement, so the token is optional;
/// when given it is sent as <c>Authorization: Bearer &lt;token&gt;</c> (a UEX "app" token), which UEX documents
/// as its authentication method. Every response is the UEX envelope
/// <c>{"status": "ok", "http_code": 200, "data": [...]}</c>; any other status is treated as "no data".
/// </remarks>
public sealed class UexClient : IDisposable
{
    private readonly HttpClient _http;
    private readonly HttpClient _postHttp;
    private readonly bool _ownsHttp;
    private readonly UexClientOptions _options;
    private readonly Dictionary<string, string>? _headers;
    private readonly TtlCache<IReadOnlyList<UexCommodityPrice>> _priceCache;
    private readonly TtlCache<IReadOnlyList<UexTerminal>> _terminalCache;
    private readonly TtlCache<IReadOnlyList<UexPlace>> _placeCache;
    private readonly TtlCache<IReadOnlyList<UexCommodity>> _commodityCache;
    private readonly TtlCache<IReadOnlyList<UexRefineryYield>> _yieldCache;
    private readonly TtlCache<IReadOnlyList<UexMarketPrice>> _marketCache;

    /// <summary>
    /// Create a client. <paramref name="apiToken"/> is optional (the read endpoints work without one). Pass an
    /// <paramref name="http"/> to share a connection pool (it is not disposed).
    /// </summary>
    public UexClient(string? apiToken = null, HttpClient? http = null, UexClientOptions? options = null)
    {
        _options = options ?? new UexClientOptions();
        _ownsHttp = http is null;
        _http = http ?? CommunityHttp.NewClient();
        // A followed redirect would hand the player's secret key to wherever it points.
        _postHttp = http ?? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
        if (!string.IsNullOrWhiteSpace(apiToken))
            _headers = new Dictionary<string, string> { ["Authorization"] = "Bearer " + apiToken.Trim() };
        _priceCache = new(_options.PriceCacheDuration, _options.TimeProvider);
        _terminalCache = new(_options.ReferenceCacheDuration, _options.TimeProvider);
        _placeCache = new(_options.ReferenceCacheDuration, _options.TimeProvider);
        _commodityCache = new(_options.ReferenceCacheDuration, _options.TimeProvider);
        _yieldCache = new(_options.ReferenceCacheDuration, _options.TimeProvider);
        _marketCache = new(_options.MarketCacheDuration, _options.TimeProvider);
    }

    /// <summary>
    /// Prices at one terminal (<paramref name="terminalId"/>) or for one commodity across every terminal
    /// (<paramref name="commodity"/>: a UEX commodity id, code like "LARA", or name like "Laranite"), or both.
    /// Empty when neither is given, nothing matched, or the service failed.
    /// </summary>
    /// <exception cref="OperationCanceledException">Only when <paramref name="ct"/> itself is cancelled.</exception>
    public Task<IReadOnlyList<UexCommodityPrice>> GetCommodityPricesAsync(int? terminalId = null, string? commodity = null, CancellationToken ct = default)
        => GetPricesAsync("commodities_prices", terminalId, commodity, ct);

    /// <summary>
    /// Every commodity price at every terminal in one request (<c>commodities_prices_all</c>): the input for
    /// <see cref="UexTradeAdvisor.BestRoutes"/>. These rows carry no location names.
    /// </summary>
    public async Task<IReadOnlyList<UexCommodityPrice>> GetAllCommodityPricesAsync(CancellationToken ct = default)
    {
        var url = new Uri(_options.BaseUrl, "commodities_prices_all");
        return await CachedAsync(_priceCache, url, ParsePrices, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Raw-commodity (unrefined ore) prices, from <c>commodities_raw_prices</c>, at one terminal and/or for one
    /// raw commodity (id, code or name). Refined ore is an ordinary commodity: use <see cref="GetCommodityPricesAsync"/>.
    /// </summary>
    public Task<IReadOnlyList<UexCommodityPrice>> GetRawCommodityPricesAsync(int? terminalId = null, string? commodity = null, CancellationToken ct = default)
        => GetPricesAsync("commodities_raw_prices", terminalId, commodity, ct);

    /// <summary>
    /// Every raw-commodity (unrefined ore) price at every terminal in one request (<c>commodities_raw_prices_all</c>).
    /// These rows carry no location names.
    /// </summary>
    public async Task<IReadOnlyList<UexCommodityPrice>> GetAllRawCommodityPricesAsync(CancellationToken ct = default)
    {
        var url = new Uri(_options.BaseUrl, "commodities_raw_prices_all");
        return await CachedAsync(_priceCache, url, ParsePrices, ct).ConfigureAwait(false);
    }

    /// <summary>The yield bonus of every raw commodity at every refinery (<c>refineries_yields</c>).</summary>
    public async Task<IReadOnlyList<UexRefineryYield>> GetRefineryYieldsAsync(CancellationToken ct = default)
    {
        var url = new Uri(_options.BaseUrl, "refineries_yields");
        return await CachedAsync(_yieldCache, url, ParseRefineryYields, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// What players ask and offer for every item on the UEX marketplace, averaged by quality, in one request
    /// (<c>marketplace_prices_averages_all</c>). Only prices in aUEC.
    /// </summary>
    public async Task<IReadOnlyList<UexMarketPrice>> GetMarketPricesAsync(CancellationToken ct = default)
    {
        var url = new Uri(_options.BaseUrl, "marketplace_prices_averages_all");
        return await CachedAsync(_marketCache, url, ParseMarketPrices, ct).ConfigureAwait(false);
    }

    /// <summary>Terminals, optionally of one <paramref name="type"/> (e.g. "commodity", "commodity_raw", "refinery_audit").</summary>
    public async Task<IReadOnlyList<UexTerminal>> GetTerminalsAsync(string? type = "commodity", CancellationToken ct = default)
    {
        var url = new Uri(_options.BaseUrl, "terminals" + Query(("type", type)));
        return await CachedAsync(_terminalCache, url, ParseTerminals, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Every space station, city and outpost (three requests), for <see cref="UexPlace.MarkArmistice"/>. Empty when any
    /// of the three lists could not be fetched, so a partial answer is never mistaken for the whole.
    /// </summary>
    public async Task<IReadOnlyList<UexPlace>> GetPlacesAsync(CancellationToken ct = default)
    {
        var lists = await Task.WhenAll(
            List("space_stations", UexPlaceKind.SpaceStation), List("cities", UexPlaceKind.City), List("outposts", UexPlaceKind.Outpost)).ConfigureAwait(false);
        return lists.Any(l => l.Count == 0) ? [] : [.. lists.SelectMany(l => l)];

        Task<IReadOnlyList<UexPlace>> List(string resource, UexPlaceKind kind)
            => CachedAsync(_placeCache, new Uri(_options.BaseUrl, resource), json => ParsePlaces(json, kind), ct);
    }

    /// <summary>Every commodity UEX knows, with its raw/refined/mineral flags.</summary>
    public async Task<IReadOnlyList<UexCommodity>> GetCommoditiesAsync(CancellationToken ct = default)
    {
        var url = new Uri(_options.BaseUrl, "commodities");
        return await CachedAsync(_commodityCache, url, ParseCommodities, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Add one trade to a player's own UEX trade log (<c>user_trades_add</c>). Sent once and never retried: when no
    /// answer arrives (<see cref="UexTradeResult.Answered"/> is false) UEX may still have saved it.
    /// </summary>
    /// <param name="trade">The trade.</param>
    /// <param name="appToken">A UEX app's bearer token (My Apps on uexcorp.space).</param>
    /// <param name="secretKey">The player's secret key, from their UEX profile.</param>
    /// <param name="production">False sends it as a test (<c>is_production: 0</c>).</param>
    /// <param name="ct">Cancels the request.</param>
    /// <exception cref="OperationCanceledException">Only when <paramref name="ct"/> itself is cancelled.</exception>
    public async Task<UexTradeResult> AddUserTradeAsync(UexUserTrade trade, string appToken, string secretKey, bool production, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(trade);
        var headers = new Dictionary<string, string> { ["Authorization"] = "Bearer " + appToken.Trim(), ["secret-key"] = secretKey.Trim() };
        var json = JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["is_production"] = production ? 1 : 0,
            ["id_terminal"] = trade.IdTerminal,
            ["id_commodity"] = trade.IdCommodity,
            ["operation"] = trade.Selling ? "sell" : "buy",
            ["scu"] = trade.Scu,
            ["price"] = trade.PricePerScu,
        });
        var response = await CommunityHttp.PostJsonAsync(_postHttp, new Uri(_options.BaseUrl, "user_trades_add"), json, _options.UserAgent,
            _options.Timeout, _options.MaxResponseBytes, headers, ct).ConfigureAwait(false);
        using var doc = response.Body is { Length: > 0 } body ? CommunityHttp.TryParse(body) : null;
        var status = doc?.RootElement.Prop("status").Str();
        return new UexTradeResult(response.Ok && string.Equals(status, "ok", StringComparison.OrdinalIgnoreCase), response.Status, status);
    }

    /// <summary>Forget every cached response.</summary>
    public void ClearCache()
    {
        _priceCache.Clear();
        _terminalCache.Clear();
        _placeCache.Clear();
        _commodityCache.Clear();
        _yieldCache.Clear();
        _marketCache.Clear();
    }

    private async Task<IReadOnlyList<UexCommodityPrice>> GetPricesAsync(string resource, int? terminalId, string? commodity, CancellationToken ct)
    {
        commodity = commodity?.Trim();
        if (terminalId is null && string.IsNullOrEmpty(commodity)) return [];
        (string, string?) commodityParam = string.IsNullOrEmpty(commodity) ? ("", null)
            : int.TryParse(commodity, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? ("id_commodity", id.ToString(CultureInfo.InvariantCulture))
            : commodity.Length <= 5 && commodity.All(c => char.IsUpper(c) || char.IsDigit(c)) ? ("commodity_code", commodity)
            : ("commodity_name", commodity);
        var url = new Uri(_options.BaseUrl, resource + Query(
            ("id_terminal", terminalId?.ToString(CultureInfo.InvariantCulture)), commodityParam));
        return await CachedAsync(_priceCache, url, ParsePrices, ct).ConfigureAwait(false);
    }

    private static string Query(params (string Name, string? Value)[] pairs)
    {
        var parts = pairs.Where(p => !string.IsNullOrEmpty(p.Name) && !string.IsNullOrWhiteSpace(p.Value))
            .Select(p => Uri.EscapeDataString(p.Name) + "=" + Uri.EscapeDataString(p.Value!))
            .ToList();
        return parts.Count == 0 ? "" : "?" + string.Join('&', parts);
    }

    private async Task<IReadOnlyList<T>> CachedAsync<T>(TtlCache<IReadOnlyList<T>> cache, Uri url, Func<string, IReadOnlyList<T>?> parse, CancellationToken ct)
    {
        var key = url.AbsoluteUri;
        if (cache.TryGet(key, out var hit)) return hit;
        var response = await CommunityHttp.GetAsync(_http, url, _options.UserAgent, _options.Timeout, _options.MaxResponseBytes, _headers, ct).ConfigureAwait(false);
        if (!response.Ok) return [];
        var parsed = parse(response.Body!);
        if (parsed is null) return [];   // a non-"ok" envelope or unparseable body is not cached
        cache.Set(key, parsed);
        return parsed;
    }

    /// <summary>The <c>data</c> array of a UEX envelope; null for anything else (including <c>status</c> other than "ok").</summary>
    private static List<JsonElement>? Rows(JsonDocument doc)
    {
        var root = doc.RootElement;
        if (root.ValueKind == JsonValueKind.Array) return [.. root.EnumerateArray()];
        if (root.Prop("status").Str() is { } status && !status.Equals("ok", StringComparison.OrdinalIgnoreCase)) return null;
        return root.Prop("data") switch
        {
            { ValueKind: JsonValueKind.Array } arr => [.. arr.EnumerateArray()],
            { ValueKind: JsonValueKind.Object } one => [one],
            _ => null,
        };
    }

    /// <summary>Parse a price response (<c>commodities_prices</c>, <c>commodities_prices_all</c> or <c>commodities_raw_prices</c>).</summary>
    public static IReadOnlyList<UexCommodityPrice>? ParsePrices(string json)
    {
        using var doc = CommunityHttp.TryParse(json);
        if (doc is null || Rows(doc) is not { } rows) return null;
        var list = new List<UexCommodityPrice>(rows.Count);
        foreach (var r in rows)
        {
            var name = r.Prop("commodity_name").Str();
            var terminal = r.Prop("terminal_name").Str();
            if (name is null || terminal is null) continue;
            list.Add(new UexCommodityPrice(
                IdCommodity: r.Prop("id_commodity").Int() ?? 0,
                CommodityName: name,
                CommodityCode: r.Prop("commodity_code").Str(),
                IdTerminal: r.Prop("id_terminal").Int() ?? 0,
                TerminalName: terminal,
                TerminalCode: r.Prop("terminal_code").Str(),
                StarSystemName: r.Prop("star_system_name").Str(),
                LocationName: Location(r),
                PriceBuy: Math.Max(0, r.Prop("price_buy").Num() ?? 0),
                PriceSell: Math.Max(0, r.Prop("price_sell").Num() ?? 0),
                ScuBuy: r.Prop("scu_buy").Num(),
                ScuSellStock: r.Prop("scu_sell_stock").Num(),
                ScuSell: r.Prop("scu_sell").Num(),
                DateModified: Timestamp(r.Prop("date_modified")))
            {
                StatusBuy = Id(r.Prop("status_buy")),
                StatusSell = Id(r.Prop("status_sell")),
            });
        }
        return list;
    }

    /// <summary>Parse a <c>marketplace_prices_averages_all</c> response.</summary>
    public static IReadOnlyList<UexMarketPrice>? ParseMarketPrices(string json)
    {
        using var doc = CommunityHttp.TryParse(json);
        if (doc is null || Rows(doc) is not { } rows) return null;
        var list = new List<UexMarketPrice>(rows.Count);
        foreach (var r in rows)
        {
            if (r.Prop("item_name").Str() is not { } name || r.Prop("id_item").Int() is not { } id) continue;
            if (r.Prop("price_avg").Num() is not { } price || price <= 0) continue;
            if (r.Prop("operation").Str() is not { } operation || operation is not ("sell" or "buy")) continue;   // not rent or trade
            if (r.Prop("currency").Str()?.ToUpperInvariant() is not ("UEC" or "AUEC")) continue;
            list.Add(new UexMarketPrice(id, name, Guid.TryParse(r.Prop("item_uuid").Str(), out var guid) ? guid : null,
                r.Prop("quality_tier").Int() ?? 0, operation == "sell", r.Prop("unit").Str() ?? "", price, r.Prop("listings_count").Int() ?? 0));
        }
        return list;
    }

    /// <summary>Parse a <c>refineries_yields</c> response.</summary>
    public static IReadOnlyList<UexRefineryYield>? ParseRefineryYields(string json)
    {
        using var doc = CommunityHttp.TryParse(json);
        if (doc is null || Rows(doc) is not { } rows) return null;
        var list = new List<UexRefineryYield>(rows.Count);
        foreach (var r in rows)
        {
            if (r.Prop("commodity_name").Str() is not { } name || r.Prop("terminal_name").Str() is not { } terminal
                || r.Prop("value").Num() is not { } value) continue;
            list.Add(new UexRefineryYield(name, terminal, r.Prop("star_system_name").Str(), Location(r), value));
        }
        return list;
    }

    /// <summary>Parse a <c>terminals</c> response.</summary>
    public static IReadOnlyList<UexTerminal>? ParseTerminals(string json)
    {
        using var doc = CommunityHttp.TryParse(json);
        if (doc is null || Rows(doc) is not { } rows) return null;
        var list = new List<UexTerminal>(rows.Count);
        foreach (var r in rows)
        {
            var name = r.Prop("name").Str() ?? r.Prop("fullname").Str() ?? r.Prop("displayname").Str();
            if (name is null || r.Prop("id").Int() is not { } id) continue;
            list.Add(new UexTerminal(
                Id: id,
                Name: name,
                Nickname: r.Prop("nickname").Str() ?? r.Prop("displayname").Str(),
                Code: r.Prop("code").Str(),
                Type: r.Prop("type").Str(),
                StarSystemName: r.Prop("star_system_name").Str(),
                PlanetName: r.Prop("planet_name").Str(),
                MoonName: r.Prop("moon_name").Str(),
                SpaceStationName: r.Prop("space_station_name").Str(),
                CityName: r.Prop("city_name").Str(),
                OutpostName: r.Prop("outpost_name").Str(),
                IsRefinery: r.Prop("is_refinery").Flag(),
                HasLoadingDock: r.Prop("has_loading_dock").Flag(),
                MaxContainerSize: r.Prop("max_container_size").Int())
            {
                IsAvailable = r.Prop("is_available_live").Int() != 0,
                IdSpaceStation = Id(r.Prop("id_space_station")),
                IdCity = Id(r.Prop("id_city")),
                IdOutpost = Id(r.Prop("id_outpost")),
            });
        }
        return list;
    }

    /// <summary>Parse a <c>space_stations</c>, <c>cities</c> or <c>outposts</c> response.</summary>
    public static IReadOnlyList<UexPlace>? ParsePlaces(string json, UexPlaceKind kind)
    {
        using var doc = CommunityHttp.TryParse(json);
        if (doc is null || Rows(doc) is not { } rows) return null;
        var list = new List<UexPlace>(rows.Count);
        foreach (var r in rows)
        {
            if (r.Prop("name").Str() is not { } name || r.Prop("id").Int() is not { } id) continue;
            list.Add(new UexPlace(kind, id, name, r.Prop("is_armistice").Int() is { } armistice ? armistice != 0 : null));
        }
        return list;
    }

    /// <summary>Parse a <c>commodities</c> response.</summary>
    public static IReadOnlyList<UexCommodity>? ParseCommodities(string json)
    {
        using var doc = CommunityHttp.TryParse(json);
        if (doc is null || Rows(doc) is not { } rows) return null;
        var list = new List<UexCommodity>(rows.Count);
        foreach (var r in rows)
        {
            if (r.Prop("name").Str() is not { } name || r.Prop("id").Int() is not { } id) continue;
            list.Add(new UexCommodity(id, name, r.Prop("code").Str(), r.Prop("kind").Str(),
                r.Prop("is_raw").Flag(), r.Prop("is_refined").Flag(), r.Prop("is_mineral").Flag(),
                r.Prop("is_illegal").Flag(), r.Prop("is_buyable").Flag(), r.Prop("is_sellable").Flag())
            {
                GameId = Guid.TryParse(r.Prop("uuid").Str(), out var guid) ? guid : null,
            });
        }
        return list;
    }

    /// <summary>An id or status code; UEX writes 0 for "none".</summary>
    private static int? Id(JsonElement? e) => e.Int() is > 0 and var id ? id : null;

    private static string? Location(JsonElement r)
        => r.Prop("space_station_name").Str() ?? r.Prop("city_name").Str() ?? r.Prop("outpost_name").Str()
           ?? r.Prop("moon_name").Str() ?? r.Prop("planet_name").Str() ?? r.Prop("orbit_name").Str();

    private static DateTimeOffset? Timestamp(JsonElement? e)
        => e.Long() is { } s && s > 0 && s < 253402300799 ? DateTimeOffset.FromUnixTimeSeconds(s) : null;

    /// <inheritdoc />
    public void Dispose()
    {
        if (!_ownsHttp) return;
        _http.Dispose();
        _postHttp.Dispose();
    }
}
