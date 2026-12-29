using System.Net;
using StarCitizen.Community.Crafting;
using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;

namespace StarCitizen.Community.Tests;

/// <summary>Recipes, mining places and marketplace prices, in the shape of live answers of December 2026, and what is worked out from them.</summary>
public class CraftingTests
{
    private const string Blueprint = "280f47b7-8434-410c-b854-380768fdccec", Ore = "fc1ec740-3047-48d8-81f0-396f4c9a90ef";
    private static readonly Guid Agricium = new("dc6fbcbb-5990-4ed5-82ee-93152dab7845"), Item = new("26838ca7-418a-47d2-8429-7339ebbb8993");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (ScWikiClient Client, FakeHandler Handler) Wiki(Func<HttpRequestMessage, HttpResponseMessage> respond)
    {
        var handler = new FakeHandler(respond);
        return (new ScWikiClient(new HttpClient(handler), new ScWikiClientOptions { TimeProvider = new ManualClock() }), handler);
    }

    private static ScIngredient Bulk(string name, double scu, ScIngredientChoice? choice = null) => new(name, null, scu, null, name) { Choice = choice };
    private static ScIngredient Gem(string name, int count) => new(name, null, null, count, name);
    private static ScRecipe Recipe(params ScIngredient[] ingredients) => new("b", "Cannon", Item, null, ingredients);
    private static UexCommodityPrice At(string terminal, string name, double buy = 0, double sell = 0, int? status = null)
        => new(1, name, null, 1, terminal, null, null, null, buy, sell, null, null, null, null) { StatusBuy = status };
    private static UexMarketPrice Ask(string name, int tier, double price, string unit = "unit", int listings = 1, bool selling = true, Guid? id = null)
        => new(9, name, id, tier, selling, unit, price, listings);
    private static ScMaterialSource Found(params (string Place, string System, double Score)[] spots)
        => new("x", ["Ship"], spots.Select(s => new ScMiningSpot(s.Place, s.System, null, 1, s.Score, null, null, s.Score)).ToList());

    [Fact]
    public async Task A_recipe_has_bulk_materials_gems_and_choices()
    {
        var (client, handler) = Wiki(_ => FakeHandler.Json($$"""
            {"data":{"uuid":"{{Blueprint}}","output_name":"Omnisky III Cannon","output_item_uuid":"{{Item}}","craft_time_seconds":540,
             "ingredients":[{"name":"Ignored","quantity":1}],
             "aspects":{"aspects":[
              {"selection_group":null,"input":{"kind":"resource","uuid":"{{Agricium}}","name":"Agricium","quantity":null,"quantity_scu":0.36,"web_url":"https://api.star-citizen.wiki/commodities/{{Ore}}"} },
              {"selection_group":{"key":"ASPECTS","required_count":1,"option_count":2},"input":{"kind":"item","uuid":"125dd723-95ad-488d-830f-62c954445ca1","name":"Saldynium (Ore)","quantity":7,"quantity_scu":null,"web_url":"https://api.star-citizen.wiki/items/125dd723-95ad-488d-830f-62c954445ca1"} },
              {"selection_group":null,"input":null}, 7]} } }
            """));

        var recipe = await client.GetRecipeAsync(Blueprint, Ct);

        Assert.NotNull(recipe);
        Assert.Equal(("Omnisky III Cannon", Item, TimeSpan.FromMinutes(9)), (recipe.Name, recipe.ItemId, recipe.CraftTime));
        Assert.Equal([new("Agricium", Agricium, 0.36, null, Ore),
            new("Saldynium (Ore)", new Guid("125dd723-95ad-488d-830f-62c954445ca1"), null, 7, "saldynium-ore") { Choice = new("ASPECTS", 1, 2) }], recipe.Ingredients);
        await client.GetRecipeAsync(Blueprint, Ct);
        Assert.Equal($"https://api.star-citizen.wiki/api/blueprints/{Blueprint}", Assert.Single(handler.Requests).RequestUri!.AbsoluteUri);
        Assert.Null(await client.GetRecipeAsync("../vehicles", Ct));
        Assert.Single(handler.Requests);
    }

    [Fact]
    public async Task Mining_places_add_up_the_deposits_that_hold_the_ore()
    {
        var (client, _) = Wiki(_ => FakeHandler.Json("""
            {"data":{"name":"Gold (Ore)","methods":["Ship"],"locations":[
              {"display_name":"ARC L5","system":"Stanton System","parent_name":"Stanton","group_probability":0.15,"resources":[
                {"key":"gold","relative_probability_max":0.18,"materials":[
                  {"is_current":true,"min_percentage":28,"max_percentage":78},{"is_current":true,"min_percentage":6,"max_percentage":12},{"is_current":false,"min_percentage":50,"max_percentage":50}]}]},
              {"display_name":"Glaciem Ring","system":"Nyx System","parent_name":"Nyx","group_probability":0.1,"resources":[
                {"key":"a","relative_probability_max":0.02,"materials":[{"is_current":true,"min_percentage":5,"max_percentage":10}]},
                {"key":"b","relative_probability_max":0.18,"materials":[{"is_current":true,"min_percentage":2,"max_percentage":5}]},
                {"key":"b","relative_probability_max":0.18,"materials":[{"is_current":true,"min_percentage":2,"max_percentage":5}]}]},
              {"display_name":null,"system":"Pyro System"}]} }
            """));

        var source = await client.GetMaterialSourceAsync(Ore, Ct);

        Assert.NotNull(source);
        Assert.Equal(["ARC L5", "Glaciem Ring"], source.Spots.Select(s => s.Place));
        Assert.Equal(("Stanton", 34d, 90d), (source.Spots[0].System, source.Spots[0].MinContent!.Value, source.Spots[0].MaxContent!.Value));
        Assert.Equal(0.20, source.Spots[1].Share, 6);
        Assert.Equal((2d, 10d), (source.Spots[1].MinContent!.Value, source.Spots[1].MaxContent!.Value));
    }

    [Fact]
    public async Task An_unlisted_material_has_no_places_but_a_dead_service_is_no_answer()
    {
        var (missing, _) = Wiki(_ => FakeHandler.Status(HttpStatusCode.NotFound));
        var (down, _) = Wiki(_ => FakeHandler.Status(HttpStatusCode.ServiceUnavailable));

        Assert.Empty((await missing.GetMaterialSourceAsync("carinite", Ct))!.Spots);
        Assert.Empty((await missing.GetShopOffersAsync(Item, Ct))!);
        Assert.Null(await missing.GetRecipeAsync(Blueprint, Ct));
        Assert.Null(await down.GetMaterialSourceAsync("carinite", Ct));
        Assert.Null(await down.GetShopOffersAsync(Item, Ct));
    }

    [Fact]
    public async Task Shop_offers_are_cheapest_first()
    {
        var (client, _) = Wiki(_ => FakeHandler.Json("""{"data":{"uex_prices":{"purchase":[{"price_buy":15461,"terminal_name":"B"},{"price_buy":14845,"terminal_name":"A"},{"price_buy":0,"terminal_name":"C"}]} } }"""));

        Assert.Equal([new(14845, "A"), new(15461, "B")], await client.GetShopOffersAsync(Item, Ct));
    }

    [Fact]
    public void Market_prices_leave_out_rent_barter_and_other_currencies()
    {
        var rows = UexClient.ParseMarketPrices($$"""
            {"status":"ok","data":[
             {"id_item":3,"item_name":"Cannon","item_uuid":"{{Item}}","quality_tier":5,"operation":"sell","currency":"UEC","unit":"unit","listings_count":4,"price_avg":"48000"},
             {"id_item":4,"item_name":"Gold","item_uuid":null,"quality_tier":0,"operation":"buy","currency":"UEC","unit":"scu","listings_count":0,"price_avg":100},
             {"id_item":5,"item_name":"A","operation":"rent","currency":"UEC","price_avg":1},
             {"id_item":6,"item_name":"B","operation":"sell","currency":"WIF","price_avg":1},
             {"id_item":7,"item_name":"C","operation":"sell","currency":"UEC","price_avg":0}]}
            """);

        Assert.Equal([new(3, "Cannon", Item, 5, true, "unit", 48000, 4), new(4, "Gold", null, 0, false, "scu", 100, 0)], rows);
    }

    [Fact]
    public void Materials_cost_the_cheapest_terminal_then_what_they_are_worth_then_what_players_ask()
    {
        var recipe = Recipe(Bulk("Agricium", 0.5), Gem("Hadanite", 7), Gem("Carinite", 2), Gem("Oddity", 1));
        UexCommodityPrice[] terminals = [At("Sold out", "Agricium", buy: 10, status: 1), At("Dear", "Agricium", buy: 9000), At("Cheap", "agricium", buy: 8000, sell: 99_999), At("Low", "Hadanite", sell: 500_000), At("High", "Hadanite", sell: 600_000)];
        UexMarketPrice[] market = [Ask("Carinite", 2, 90_000), Ask("Carinite", 1, 10, listings: 0), Ask("Carinite", 3, 5, "box"), Ask("Carinite", 2, 1, selling: false)];

        var cost = CraftCost.Of(recipe, terminals, market);

        Assert.Equal([4000, 4200, 180_000, null], cost.Materials.Select(m => m.Price is { } p ? Math.Round(p.Cost, 3) : (double?)null));
        Assert.Equal([MaterialPriceSource.Shop, MaterialPriceSource.SellValue, MaterialPriceSource.Players, null], cost.Materials.Select(m => m.Price?.Source));
        Assert.Equal(["Cheap", "High"], cost.Materials.Take(2).Select(m => m.Price!.Terminal));
        Assert.Equal(188_200, cost.Total, 3);
        Assert.False(cost.IsComplete);
    }

    [Fact]
    public void A_quality_is_priced_by_players_in_units_whose_size_is_known()
    {
        var recipe = Recipe(Bulk("Gold", 0.02), Gem("Hadanite", 2));
        UexMarketPrice[] market = [Ask("Gold", 5, 30_000, "cscu"), Ask("Gold", 5, 4_000_000, "scu"), Ask("Gold", 5, 1, "unit"), Ask("Gold", 6, 1, "scu"), Ask("Hadanite", 5, 100), Ask("Hadanite", 5, 1, "scu")];

        var cost = CraftCost.Of(recipe, [At("T", "Gold", buy: 1)], market, 5);

        Assert.Equal(60_000 + 200, cost.Total, 3);
        Assert.True(cost.IsComplete);
    }

    [Fact]
    public void Of_a_choice_only_the_cheapest_count()
    {
        var two = new ScIngredientChoice("ASPECTS", 2, 3);
        var recipe = Recipe(Bulk("A", 1, two), Bulk("B", 1, two), Bulk("C", 1, two), Bulk("D", 1));

        var cost = CraftCost.Of(recipe, [At("T", "A", buy: 30), At("T", "B", buy: 10), At("T", "D", buy: 1)], []);

        Assert.Equal([true, true, false, true], cost.Materials.Select(m => m.Counted));
        Assert.Equal(41, cost.Total);
        Assert.True(cost.IsComplete);
    }

    [Fact]
    public void Asking_prices_are_for_this_item_only()
    {
        UexMarketPrice[] market = [Ask("Cannon", 5, 9, id: Item), Ask("Cannon", 0, 5, id: Item), Ask("Cannon", 1, 7, id: Guid.NewGuid()), Ask("Cannon", 2, 8, "set", id: Item), Ask("Cannon", 3, 8, selling: false, id: Item)];

        Assert.Equal([5, 9], CraftCost.AskingPrices(Recipe(), market).Select(m => m.Price));
        Assert.Equal(9, CraftCost.MarketItemId(Recipe(), market));
        Assert.Null(CraftCost.MarketItemId(Recipe(), []));
    }

    [Fact]
    public void One_place_with_two_materials_beats_the_best_place_for_each()
    {
        var (gold, iron, gem, rare, down) = (Bulk("Gold", 1), Bulk("Iron", 1), Gem("Gem", 1), Bulk("Rare", 1), Bulk("Down", 1));
        (ScIngredient, ScMaterialSource?)[] materials =
        [
            (gold, Found(("Yela", "Stanton", 0.5), ("ARC L5", "Stanton", 0.6), ("Ring", "Nyx", 0.9))),
            (iron, Found(("Yela", "Stanton", 0.5), ("HUR L1", "Stanton", 0.6))),
            (gem, Found()), (rare, Found(("Ring", "Nyx", 1))), (down, null),
        ];

        var plan = MiningPlan.For(materials, "stanton");

        var stop = Assert.Single(plan.Stops);
        Assert.Equal("Yela", stop.Place);
        Assert.Equal(["Gold", "Iron"], stop.Finds.Select(f => f.Ingredient.Name));
        Assert.Equal((2, "Rare", "Gem"), (plan.Found, Assert.Single(plan.Elsewhere).Name, Assert.Single(plan.Unknown).Name));
        Assert.Equal(["ARC L5"], MiningPlan.Alternatives(materials[0].Item2!, "Stanton", "Yela", 3).Select(s => s.Place));
    }
}
