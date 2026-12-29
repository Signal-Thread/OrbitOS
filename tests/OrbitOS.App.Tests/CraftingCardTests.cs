using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SignalThread.Orbit.GameLog;
using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Tests;

/// <summary>The Crafting card: pick a blueprint, see its cost and where to mine, follow the player's star system.</summary>
public sealed class CraftingCardTests
{
    private static readonly Guid Gold = Guid.NewGuid();

    private sealed class Rig
    {
        public string? Blocked { get; set; }
        public bool WikiDown { get; set; }
        public bool UexDown { get; set; }
        public int Lookups { get; private set; }
        public string? Bought { get; set; }
        public CraftingChoice? Saved { get; private set; }
        public HashSet<string> Owned { get; } = [];
        public List<string> Opened { get; } = [];
        public TaskCompletionSource? Hold { get; set; }
        public ScCraftingViewModel Vm { get; }

        public Rig() => Vm = new ScCraftingViewModel(new ScCraftingLookups(
            text => Task.FromResult<IReadOnlyList<ScBlueprint>?>(WikiDown ? null : [new("rifle", "Rifle", "FPS Weapon", 1, false), new("other", "Other", null, 1, false), new("start", "Starter", null, 0, true)]),
            async id =>
            {
                Lookups++;
                if (id == "rifle" && Hold is { } hold) await hold.Task;
                return WikiDown ? null : new ScRecipe(id, id, Guid.Empty, TimeSpan.FromMinutes(3), [new("Gold", Gold, 0.02, null, "gold"), new("Gem", null, null, 7, "gem")]);
            },
            key => Task.FromResult<ScMaterialSource?>(WikiDown ? null : key == "gold"
                ? new("Gold (Ore)", ["Ship"], [new("Yela", "Stanton", "Crusader", 1, 0.2, 2, 10, 0.1), new("Ring", "Nyx", "Nyx", 1, 0.1, 5, 10, 0.05)]) : new(key, [], [])),
            _ => Task.FromResult<IReadOnlyList<ScShopOffer>?>(WikiDown ? null : [new(5000, "Shop")]),
            () => Task.FromResult<IReadOnlyList<UexCommodityPrice>>(UexDown ? [] : [new(1, "Gold", null, 1, "TDD", null, null, null, 25_000, 0, null, null, null, null)]),
            () => Task.FromResult<IReadOnlyList<UexMarketPrice>>(UexDown ? [] : [new(42, "rifle", null, 5, true, "unit", 2_000_000, 3)])),
            () => Blocked, c => Saved = c, id => id == Gold ? Bought : null, Owned.Contains, (url, _) => Opened.Add(url));

        public async Task Pick(string id)
        {
            Vm.Query = "ri";
            await Vm.SearchCommand.ExecuteAsync(null);
            await Vm.PickCommand.ExecuteAsync(Vm.Hits.Single(h => h.Id == id));
        }
    }

    [Fact]
    public async Task A_picked_blueprint_shows_materials_cost_and_where_to_mine()
    {
        var rig = new Rig { Bought = "Yours" };
        await rig.Pick("rifle");
        var vm = rig.Vm;

        Assert.Equal("at least 500 aUEC", vm.Cost);
        Assert.Contains("Gem", vm.CostDetail);
        Assert.Equal([("Gold", "2 cSCU", "500", "Yours"), ("Gem", "7 ×", "?", "")], vm.Materials.Select(m => (m.Name, m.Amount, m.Price, m.Stock)));
        Assert.Equal("1. Yela (Crusader)", Assert.Single(vm.Stops).Title);
        Assert.Equal("Ship mining · in 20% of deposits, 2–10% of each", vm.Stops[0].Finds.Single().Detail);
        Assert.Equal("No known mining place: Gem.", vm.MiningNote);
        Assert.Equal(["Stanton (1 of 1)", "Pyro (0 of 1)", "Nyx (1 of 1)"], vm.Systems.Select(s => s.Label));
        Assert.Contains("5,000", vm.ShopPrice);
        Assert.Equal(("rifle", 1), (rig.Saved!.BlueprintId, rig.Saved.Quantity));
        Assert.Equal("", vm.Status);
        Assert.False(vm.NeedsLoad);

        vm.Quantity = "100";
        Assert.Equal("at least 50,000 aUEC", vm.Cost);
        Assert.Equal("2 SCU", vm.Materials[0].Amount);
        Assert.Equal("Takes 5 h", vm.CraftTime);
        Assert.Equal(100, rig.Saved.Quantity);

        vm.Quantity = "lots";
        Assert.Contains("how many", vm.Status);
        Assert.Equal(100, rig.Saved.Quantity);
    }

    [Fact]
    public async Task Search_results_say_which_blueprints_are_owned()
    {
        var rig = new Rig { Vm = { Query = "ri" } };
        rig.Owned.Add("Other");
        await rig.Vm.SearchCommand.ExecuteAsync(null);
        Assert.Equal(["Rifle (Not Owned)", "Other (Owned)", "Starter (Owned)"], rig.Vm.Hits.Select(h => $"{h.Name} {h.Mark}"));

        rig.Owned.Add("Rifle");
        rig.Vm.ShowHits();
        Assert.Equal("(Owned)", rig.Vm.Hits[0].Mark);
    }

    [Fact]
    public async Task A_blueprint_received_while_searching_becomes_owned()
    {
        using var vm = new StarCitizenViewModel(() => new OrbitOSSettings(), () => true);
        vm.Start();
        vm.Crafting.Query = "rifle";
        await vm.Crafting.SearchCommand.ExecuteAsync(null);
        Assert.Equal(["(Not Owned)", "(Owned)"], vm.Crafting.Hits.Select(h => h.Mark));

        vm.Blueprints.AddOwnedCommand.Execute("Parallax Energy Assault Rifle");
        Assert.Equal(["(Owned)", "(Owned)"], vm.Crafting.Hits.Select(h => h.Mark));
    }

    [Fact]
    public async Task The_star_system_follows_the_player_until_they_pick_another()
    {
        var rig = new Rig();
        await rig.Pick("rifle");
        rig.Vm.Follow("Nyx");
        Assert.Equal(("Nyx", "1. Ring"), (rig.Vm.System.Name, rig.Vm.Stops.Single().Title));

        rig.Vm.System = rig.Vm.Systems.Single(s => s.Name == "Pyro");
        rig.Vm.Follow("Stanton");
        Assert.Equal("Pyro", rig.Vm.System.Name);
        Assert.Contains("not in Pyro, only in Nyx and Stanton", rig.Vm.MiningNote);

        rig.Vm.System = rig.Vm.Systems.Single(s => s.Name == "Stanton");   // where they are: follow again
        rig.Vm.Follow("Nyx");
        Assert.Equal("Nyx", rig.Vm.System.Name);
    }

    [Fact]
    public async Task Links_go_to_the_items_listings_and_to_listing_one()
    {
        var rig = new Rig();
        await rig.Pick("rifle");
        rig.Vm.OpenListingsCommand.Execute(null);
        rig.Vm.OpenAdvertiseCommand.Execute(null);
        await rig.Pick("other");
        rig.Vm.OpenListingsCommand.Execute(null);

        // "rifle" has no market id to match by, so by name; "other" was never listed.
        Assert.Equal(["https://uexcorp.space/marketplace/?id_item=42", "https://uexcorp.space/marketplace/advertise", "https://uexcorp.space/marketplace/"], rig.Opened);
    }

    [Fact]
    public async Task A_service_that_is_down_offers_another_try()
    {
        var rig = new Rig { UexDown = true };
        await rig.Pick("rifle");
        Assert.True(rig.Vm.NeedsLoad);
        Assert.Equal(("", ""), (rig.Vm.Cost, rig.Vm.Materials[0].Price));
        Assert.Single(rig.Vm.Stops);

        rig.UexDown = false;
        await rig.Vm.LookUpCommand.ExecuteAsync(null);
        Assert.False(rig.Vm.NeedsLoad);
        Assert.Equal(1, rig.Lookups);

        rig.WikiDown = true;
        rig.Vm.Load(new CraftingChoice { BlueprintId = "rifle", Name = "Rifle" });
        await rig.Vm.LookUpAsync();
        Assert.True(rig.Vm.NeedsLoad);
        Assert.False(rig.Vm.HasRecipe);
        Assert.Contains("did not answer", rig.Vm.Status);
    }

    [Fact]
    public async Task Nothing_is_looked_up_while_online_lookups_are_off()
    {
        var rig = new Rig { Blocked = "Off." };
        rig.Vm.Load(new CraftingChoice { BlueprintId = "rifle", Name = "Rifle" });
        await rig.Vm.LookUpAsync();

        Assert.Equal((0, "Off.", "Rifle"), (rig.Lookups, rig.Vm.Status, rig.Vm.Summary));
    }

    [Fact]
    public async Task A_late_answer_for_the_previous_blueprint_is_dropped()
    {
        var rig = new Rig { Hold = new TaskCompletionSource() };
        var first = rig.Pick("rifle");
        await rig.Pick("other");
        rig.Hold.SetResult();
        await first;

        Assert.Equal("other", rig.Vm.Name.ToLowerInvariant());
        Assert.False(rig.Vm.Loading);
        rig.Vm.OpenListingsCommand.Execute(null);
        Assert.Equal("https://uexcorp.space/marketplace/", rig.Opened.Single());
    }

    [Theory]
    [InlineData("Stanton", "Stanton", "microTech")]
    [InlineData("Pyro", "Pyro System", "Monox")]
    [InlineData(null, "Stanton Gateway")]
    [InlineData(null)]
    public void The_star_system_is_read_from_the_place(string? expected, params string[] path) => Assert.Equal(expected, StarCitizenViewModel.SystemOf(path));

    [Fact]
    public void A_purchase_in_the_game_log_says_where_some_may_be_until_it_is_sold()
    {
        var now = new DateTimeOffset(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);
        var settings = new OrbitOSSettings();
        var vm = new StarCitizenViewModel(() => settings);
        CommodityTradeRequested Trade(bool selling, decimal scu) => new(now, "SCShop", selling, 100) { ResourceGuid = Gold, Scu = scu };

        vm.ApplyLogEvent(Trade(false, 1));   // place not known
        Assert.Null(vm.LastBought(Gold));

        vm.ApplyLogEvent(new LocationChanged(now, "Area18"));
        vm.ApplyLogEvent(Trade(false, 2));
        vm.ApplyLogEvent(Trade(false, 0.5m));
        Assert.StartsWith("You last bought 2.5 SCU at Area18", vm.LastBought(Gold));
        Assert.Null(vm.LastBought(Guid.NewGuid()));

        vm.ApplyLogEvent(Trade(true, 1));
        Assert.Null(vm.LastBought(Gold));
    }

    [Fact]
    public void A_saved_layout_gains_the_crafting_tab_with_both_cards()
    {
        var settings = new OrbitOSSettings();
        settings.Dashboard = StarCitizenViewModel.DefaultDashboard();
        settings.Dashboard.Workspaces.RemoveAll(w => w.Id == StarCitizenViewModel.CraftingTab);
        settings.OfferedDefaultTabs = settings.Dashboard.Workspaces.Select(w => w.Id).ToList();
        var vm = new StarCitizenViewModel(() => settings);

        vm.SelectTabCommand.Execute(StarCitizenViewModel.CraftingTab);

        Assert.Equal(["sc.crafting", "sc.blueprints"], vm.Cards.Select(c => c.Id));
    }
}
