# StarCitizen.Community (experimental)

.NET clients for two fan-run Star Citizen data services, plus pure helpers over their data. Read-only, except for
`UexClient.AddUserTradeAsync`.
No dependency on OrbitOS. Nothing here touches the game.

| Type | Purpose |
|---|---|
| `Wiki.ScWikiClient` | `GetVehicleAsync(nameOrClass)` → `ScShipSpecs` (or null), `GetCommodityNameAsync(gameId)` → name (or null), `SearchBlueprintsAsync(text)` → blueprints, `GetBlueprintMissionsAsync(name)` → the missions that can reward one, `GetRecipeAsync(id)` → its materials, `GetMaterialSourceAsync(key)` → where one is mined, `GetShopOffersAsync(itemId)` → shops that sell an item, from the Star Citizen Wiki API |
| `Wiki.ScCargoLoader` | `Fill(grids)` and `Load(grids, wanted)` place cargo boxes in `ScShipSpecs.CargoGrids`; pure, no network |
| `Uex.UexClient` | Commodity prices (one terminal or one commodity, or everything), raw-ore prices, terminals, commodities from UEX Corp API 2.0; `AddUserTradeAsync` adds a trade to a player's own trade log |
| `Crafting.CraftCost` | `Of(recipe, prices, market, qualityTier)` prices a recipe's materials; `AskingPrices` is what players ask for the item |
| `Crafting.MiningPlan` | `For(materials, system)` picks the fewest places in a star system that have them all |
| `Uex.UexTradeAdvisor` | `BestRoutes(prices, cargoScu, budget, top)` ranks single-hop buy→sell runs; `BestOreSellTerminals(prices, ore, top, scu)` for mining |
| `Uex.UexRoutePlanner` | `Plan(prices, terminals, request)` chains trades from a location until they loop |

Shared behaviour: per-request timeout (15 s wiki, 20 s UEX), body-size cap, `User-Agent: OrbitOS` (no user,
machine or version details), in-memory cache of successful answers only (24 h wiki specs; 10 min UEX prices;
6 h UEX terminals/commodities/refinery yields). No public method throws for network, HTTP or JSON problems: they return
null / an empty list. Only cancelling the caller's own token throws. Nothing is logged.

## Star Citizen Wiki API — `https://api.star-citizen.wiki`

Endpoints used (shapes from the OpenAPI annotations in
[StarCitizenWiki/API](https://github.com/StarCitizenWiki/API): `app/Http/Controllers/Api/Game/VehicleController.php`
and `app/Http/Resources/Game/Vehicle/VehicleResource.php`, read December 2026):

- `GET /api/vehicles/{identifier}?locale=en_EN`: identifier is a name, slug, class name (e.g. `DRAK_Cutlass_Black`)
  or UUID. Returns `{"data": {vehicle}}`, or 404.
- `GET /api/vehicles?filter[query]=...&page[size]=20&locale=en_EN`: partial match on name or class name; returns
  `{"data": [...], "links": ..., "meta": ...}`. Used when the show route returns 404. If the input looks like a
  class name, a display-name guess (`DRAK_Cutlass_Black` → `Cutlass Black`) is searched too.

- `GET /api/blueprints?filter[query]=...&page[size]=50&sort=-unlocking_missions_count`: partial match on the crafted item's name.
- `GET /api/missions?filter[blueprint_name]=...&page[size]=200`: exact match on the crafted item's name. In a mission's
  `blueprints[]`, `uuid` is the item's, not the blueprint's, so blueprints are matched by name. The Wiki also gives a
  `chance` per blueprint, but it is 1 for every item of a pool of several, so it is not read.
- `GET /api/missions/{uuid}`: `starmap_locations[]` with purpose `availability` has the places a mission is offered in, which
  the list route lacks. This client doesn't ask for it (one blueprint can have close to 200 missions): OrbitOS ships the
  places, collected by `tools/update-mission-areas.py`.
- `GET /api/blueprints/{uuid}`: materials from `aspects.aspects[]`. Slots with the same `selection_group` are a choice
  (`required_count` of `option_count`); the plain `ingredients[]` list doesn't say so.
- `GET /api/commodities/{uuid or slug}`: `locations[]`, only on the unrefined commodity (a bulk material's `web_url` has the ore's
  id; gems are found by slug, as their item record has no locations). Megabytes of JSON, a few KB compressed. The
  chance shown is the sum of `resources[].relative_probability_max` over the kinds of deposit there. 404 means no known place.
- `GET /api/items/{uuid}`: `uex_prices.purchase[]`. Gems are 0.001 SCU each (`dimension.volume`), which UEX's price per SCU needs.

Fields read for vehicles: `name`, `class_name`, `manufacturer.{name,code}`, `career`, `role`, `foci[]`, `size_class`, `size`,
`crew.{min,max}`, `cargo_capacity`, `speed.{scm,max}`, `quantum.quantum_fuel_capacity`, `fuel.capacity`
(hydrogen), `shield.hp` (falls back to the deprecated `shield_hp`), `health`, `uex_prices.purchase[].price_buy`
(the cheapest becomes `PriceAuec`), `msrp`, `pledge_url`, `web_url`, `version`. Translatable fields come back as
plain strings with `?locale=`, or as `{"en_EN": ...}` objects without it; both are handled.

Terms and limits, from the developer page (`/developers`): credit api.star-citizen.wiki in public projects;
commercial use is not allowed; it is an unofficial fan site, not affiliated with Cloud Imperium. The only rate
limit it states is 60 requests/minute per IP for search. A lookup here costs at most 3 requests and found ships
are cached for 24 h. There is no auth.

## UEX Corp API 2.0 — `https://api.uexcorp.uk/2.0/`

The documentation lives at <https://uexcorp.space/api/documentation/>. It now points at the `api.uexcorp.uk`
host, not the older `uexcorp.space/api/2.0`. Change it with `UexClientOptions.BaseUrl` if it moves again.

Endpoints used. All are documented with no authorization requirement.

| Method | Endpoint | Notes |
|---|---|---|
| `GetCommodityPricesAsync(terminalId?, commodity?)` | `commodities_prices?id_terminal=&id_commodity=/commodity_code=/commodity_name=` | at least one filter is required (else no request is made); includes location names |
| `GetAllCommodityPricesAsync()` | `commodities_prices_all` | every price row in one call; no location names |
| `GetRawCommodityPricesAsync(terminalId?, commodity?)` | `commodities_raw_prices` | raw (unrefined) ore |
| `GetAllRawCommodityPricesAsync()` | `commodities_raw_prices_all` | every raw price row in one call; no location names |
| `GetRefineryYieldsAsync()` | `refineries_yields` | yield bonus in percent per raw commodity and refinery |
| `GetTerminalsAsync(type = "commodity")` | `terminals?type=` | |
| `GetPlacesAsync()` | `space_stations`, `cities`, `outposts` | for `is_armistice`, which `terminals` lacks; `UexPlace.MarkArmistice` joins them |
| `GetMarketPricesAsync()` | `marketplace_prices_averages_all` | what players ask and offer, by quality tier (0 is none given, 1 to 7 are 1–499 up to 950–1000); `unit` varies, and for bulk goods only `scu` and `cscu` say how much |
| `GetCommoditiesAsync()` | `commodities` | raw/refined/mineral flags |

Every response is the envelope `{"status": "ok", "http_code": 200, "data": [...]}`. Any other `status`
(e.g. `missing_required_input`, `requests_limit_reached`) counts as no data and is not cached. Prices are
aUEC per SCU, and `0` means "not traded here". The `commodity` argument is read as an id when it is numeric,
as a UEX code when it is 1–5 upper-case letters or digits (`LARA`), and otherwise as a name.

**Token.** The read endpoints need none. UEX documents Bearer-token authentication with tokens created under
"My Apps" on uexcorp.space, so the constructor takes an optional `apiToken` and sends it as
`Authorization: Bearer <token>`. The CLI reads one from `UEX_API_TOKEN` if it is set. Never commit a token.

**Trade log.** `POST user_trades_add` needs the app token and the player's `secret-key` header (from their UEX profile;
their RSI account must be verified). `is_production: 0` marks a test; UEX doesn't document what it does with one. The
request is never retried or redirected: when `UexTradeResult.Answered` is false, UEX may have saved the trade anyway.
UEX's `uuid` is empty for most commodities, so the log's `resourceGUID` is matched by name through the wiki's
`GET /api/commodities/{uuid}`.

**Rate limits (documentation page):** 172,800 requests/day or 120 requests/minute. Server-side caching is
30 min for prices (they update hourly), 1 h for commodities and 12 h for terminals. Our 10 min price cache means
a busy UI costs at most a few requests per hour.

**Terms** (<https://uexcorp.space/about/terms>, section 5, and the docs page): "You're welcome to use the UEX API
in any project, open source or closed, free or paid". An optional "Powered by UEX" badge is offered. The API is a
work in progress: endpoints may change or be removed, and apps are expected to follow the latest docs. Access can
be revoked for misuse. Data is community-reported with no guarantee of accuracy, so show it as such. UEX is not
affiliated with Cloud Imperium Games.

## Helpers

- `BestRoutes` pairs each commodity's buy rows with sell rows at a *different* terminal. The SCU carried is
  `min(hold, floor(budget / buy price), reported buy stock, reported sell demand)`. Stock and demand only limit it
  when UEX reported a positive figure: a 0 can mean "not reported". Sold out is `status_buy` 1 and no demand is
  `status_sell` 7 (`commodities_status`); both are skipped here and in `UexRoutePlanner`. Results are ranked by run profit, then margin per SCU, then lower outlay.
  Single hop only: no distances, travel time, pad sizes or risk.
- `UexRoutePlanner.Plan` starts at the player's market (or with an empty trip to the best first pick-up when they are
  in space or have nothing worth carrying there), chains one-commodity trades, and closes them into a loop. Money
  earned pays for later legs. Routes are compared by profit over 12 trips: the lead-in once, then laps. The trip that
  closes a loop may be empty. `ArmisticeOnly` keeps every stop in an armistice zone. It is a bounded search, and like `BestRoutes` it ignores distance and travel time.
- `BestOreSellTerminals` ranks rows that buy the named ore (by name or code) by sell price. A trailing
  `(Ore)` / `(Raw)` is ignored, so `"Quantanium"` matches raw-price rows named `"Quantanium (Raw)"`. Pass
  `commodities_prices` rows for refined ore and `commodities_raw_prices` rows for raw ore.

## CLI

```sh
dotnet run --project src/OrbitOS.Cli -- --sc-ship "Cutlass Black"   # or DRAK_Cutlass_Black
dotnet run --project src/OrbitOS.Cli -- --sc-trade 96 100000 --from "Area18" --armistice   # hold SCU, budget aUEC, start, armistice zones only
```
