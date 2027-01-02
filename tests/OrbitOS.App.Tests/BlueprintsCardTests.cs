using Nexus.Core.Dashboard;
using OrbitOS.App.Services;
using OrbitOS.App.Services.Blueprints;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SignalThread.Orbit.GameLog;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Tests;

/// <summary>The Blueprints card: search, the chosen list, the contracts by giver, and ticking off received blueprints.</summary>
public sealed class BlueprintsCardTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

    private static ScBlueprintMission Mission(string title, string? giver, string system, int? reputation, double? minutes, params string[] blueprints)
        => new(title, giver, [system], reputation is null ? null : "Rank " + reputation, reputation, minutes, false, blueprints);

    private static readonly ScBlueprintMission[] World =
    [
        Mission("Hard", "Foxwell", "Stanton", 750, 20, "Rifle", "Arms"),
        Mission("Easy", "Foxwell", "Stanton", 0, 10, "Rifle", "Arms"),
        Mission("Data", "Bit Zeros", "Nyx", 350, 12, "Arms"),
        Mission("Data", "Bit Zeros", "Stanton", 0, 11, "Arms"),
        Mission("Mystery", null, "Pyro", null, null, "Helmet"),
    ];

    private static readonly MissionAreas Areas = MissionAreas.Parse(MissionAreasTests.Json);

    private sealed class Rig
    {
        public List<string> Asked { get; } = [];
        public string? Blocked { get; set; }
        public bool Down { get; set; }
        public OwnedBlueprints Owned { get; } = new([], () => { });
        public IReadOnlyList<WantedBlueprint> Saved { get; private set; } = [];
        public ScBlueprintsViewModel Vm { get; }

        public Rig(params WantedBlueprint[] wanted)
        {
            Vm = new ScBlueprintsViewModel(
                (text, _) => Task.FromResult<IReadOnlyList<ScBlueprint>?>(Down ? null
                    : new[] { "Arms", "Helmet", "Rifle" }.Where(n => n.Contains(text, StringComparison.OrdinalIgnoreCase)).Select(n => new ScBlueprint(n, n, "Armor", 2, false)).ToList()),
                (name, _) =>
                {
                    Asked.Add(name);
                    return Task.FromResult<IReadOnlyList<ScBlueprintMission>?>(Down ? null : World.Where(m => m.Blueprints.Contains(name)).ToList());
                },
                new OnlineLookups(() => Blocked), s => Saved = s, new BlueprintCatalog(["Arms", "Helmet", "Rifle", "Rifle Battery"]), Areas) { Clock = () => T0 };
            Vm.Load(wanted, Owned);
        }

        public async Task Choose(string name)
        {
            Vm.Query = name;
            await Vm.SearchCommand.ExecuteAsync(null);
            await Vm.AddCommand.ExecuteAsync(Vm.Hits.Single(h => h.Name == name));
        }
    }

    [Fact]
    public async Task Chosen_blueprints_list_contracts_by_giver_the_most_useful_first()
    {
        var rig = new Rig();
        await rig.Choose("Arms");
        await rig.Choose("Rifle");

        Assert.Equal(["Foxwell", "Bit Zeros"], rig.Vm.Givers.Select(g => g.Giver));
        Assert.Equal(
            [new("Easy", "Offered in: Stanton", false, "open to Rank 0 · about 10 min", "Can give: Arms, Rifle"), new("Hard", "Offered in: Stanton", false, "needs Rank 750 · about 20 min", "Can give: Arms, Rifle")],
            rig.Vm.Givers[0].Missions);
        // One title in two star systems is one row, with the easier standing.
        Assert.Equal(new ScBlueprintMissionRow("Data", "Offered in: Nyx, Stanton", false, "open to Rank 0 · about 11–12 min", "Can give: Arms"), Assert.Single(rig.Vm.Givers[1].Missions));
        Assert.Equal(["Arms", "Rifle"], rig.Saved.Select(w => w.Name));
        Assert.Equal(["Arms", "Rifle"], rig.Asked);
        Assert.Equal("", rig.Vm.Status);
    }

    [Fact]
    public async Task A_mission_without_giver_or_details_is_still_listed()
    {
        var rig = new Rig();
        await rig.Choose("Helmet");
        var giver = Assert.Single(rig.Vm.Givers);
        Assert.Equal("Giver not known", giver.Giver);
        Assert.Equal(new ScBlueprintMissionRow("Mystery", "Offered in: Pyro", false, "", "Can give: Helmet"), Assert.Single(giver.Missions));
    }

    private static ScBlueprintsViewModel Card(params ScBlueprintMission[] missions)
    {
        var vm = new ScBlueprintsViewModel((_, _) => Task.FromResult<IReadOnlyList<ScBlueprint>?>([]),
            (name, _) => Task.FromResult<IReadOnlyList<ScBlueprintMission>?>(missions.Where(m => m.Blueprints.Contains(name)).ToList()),
            new OnlineLookups(() => null), _ => { }, new BlueprintCatalog([]), Areas);
        vm.Load(missions.SelectMany(m => m.Blueprints).Distinct().Select(b => new WantedBlueprint { Name = b }), new OwnedBlueprints([], () => { }));
        return vm;
    }

    [Fact]
    public async Task Missions_offered_where_the_player_is_come_first()
    {
        var vm = Card(
            Mission("Best", "Foxwell", "Stanton", 0, 5, "Arms", "Rifle") with { Id = "stanton" },
            Mission("Easy", "Headhunters", "Pyro", 0, 5, "Arms") with { Id = "monox" },
            Mission("Hard", "Headhunters", "Pyro", 750, 5, "Arms") with { Id = "bloom" });
        await vm.LoadMissionsAsync();
        Assert.Equal(["Foxwell", "Headhunters"], vm.Givers.Select(g => g.Giver));

        vm.Follow(["Pyro", "Bloom"]);
        Assert.Equal(["Headhunters", "Foxwell"], vm.Givers.Select(g => g.Giver));
        Assert.Equal([("Hard", true, "Offered here: Bloom, Rat's Nest (Pyro)"), ("Easy", false, "Offered near: Pyro I, Monox (Pyro)")],
            vm.Givers[0].Missions.Select(m => (m.Title, m.Here, m.Offered)));

        vm.Follow([]);
        Assert.Equal(["Foxwell", "Headhunters"], vm.Givers.Select(g => g.Giver));
    }

    [Fact]
    public async Task What_a_contract_is_like_here_is_not_mixed_with_elsewhere()
    {
        var vm = Card(
            Mission("Hit", "Headhunters", "Pyro", 0, 5, "Arms") with { Id = "monox" },
            Mission("Hit", "Headhunters", "Pyro", 750, 9, "Arms") with { Id = "bloom" });
        await vm.LoadMissionsAsync();
        Assert.Equal("Offered in: all of Pyro", Assert.Single(vm.Givers[0].Missions).Offered);

        vm.Follow(["Pyro", "Bloom"]);
        Assert.Equal([(true, "needs Rank 750 · about 9 min"), (false, "open to Rank 0 · about 5 min")], vm.Givers[0].Missions.Select(m => (m.Here, m.Detail)));
    }

    [Fact]
    public async Task One_title_that_gives_other_blueprints_elsewhere_is_two_rows()
    {
        var vm = Card(
            Mission("Hit", "Headhunters", "Pyro", 0, 5, "Arms") with { Id = "monox" },
            Mission("Hit", "Headhunters", "Pyro", 0, 5, "Rifle") with { Id = "bloom" });
        await vm.LoadMissionsAsync();
        Assert.Equal([("Offered near: Pyro I, Monox (Pyro)", "Can give: Arms"), ("Offered near: Bloom, Rat's Nest (Pyro)", "Can give: Rifle")],
            vm.Givers[0].Missions.Select(m => (m.Offered, m.Rewards)));
    }

    [Fact]
    public async Task Moving_sends_nothing_and_leaves_an_unchanged_list_alone()
    {
        var rig = new Rig(new WantedBlueprint { Name = "Arms" });
        await rig.Vm.LoadMissionsAsync();
        var before = rig.Vm.Givers.ToList();
        rig.Vm.Follow(["Pyro", "Bloom"]);
        Assert.Equal(["Arms"], rig.Asked);
        Assert.Equal(before.Count, rig.Vm.Givers.Count);
        Assert.All(before.Zip(rig.Vm.Givers), p => Assert.Same(p.First, p.Second));
    }

    [Fact]
    public async Task A_received_blueprint_is_ticked_off_and_its_contracts_leave()
    {
        var rig = new Rig(new WantedBlueprint { Name = "Arms" }, new WantedBlueprint { Name = "Rifle" });
        await rig.Vm.LoadMissionsAsync();

        rig.Owned.Received([("arms ", T0)]);

        Assert.Equal("1 of 2 received", rig.Vm.Summary);
        Assert.Equal([true, false], rig.Saved.Select(w => w.Have));
        Assert.Equal("Foxwell", Assert.Single(rig.Vm.Givers).Giver);
        Assert.All(rig.Vm.Givers[0].Missions, m => Assert.Equal("Can give: Rifle", m.Rewards));
        rig.Owned.Received([("Rifle", T0)]);
        Assert.Empty(rig.Vm.Givers);
        Assert.Equal("You have every blueprint you chose.", rig.Vm.Status);
    }

    [Fact]
    public async Task What_the_game_reports_does_not_change_what_is_looked_up()
    {
        var rig = new Rig(new WantedBlueprint { Name = "Arms", Have = true }, new WantedBlueprint { Name = "Rifle" });
        await rig.Vm.LoadMissionsAsync();
        Assert.Equal(["Arms", "Rifle"], rig.Asked);
    }

    [Fact]
    public async Task A_blueprint_the_player_has_is_added_as_received()
    {
        var rig = new Rig();
        rig.Owned.Received([("Arms", T0)]);
        await rig.Choose("Arms");
        Assert.True(rig.Vm.Wanted.Single().Have);
    }

    [Fact]
    public async Task Nothing_is_sent_while_lookups_are_off()
    {
        var rig = new Rig(new WantedBlueprint { Name = "Arms" }) { Blocked = "Off." };
        rig.Vm.Query = "Rifle";
        await rig.Vm.SearchCommand.ExecuteAsync(null);
        await rig.Vm.LoadMissionsAsync();

        Assert.Empty(rig.Asked);
        Assert.Equal(("Off.", "Off."), (rig.Vm.SearchStatus, rig.Vm.Status));
    }

    [Fact]
    public async Task A_service_that_is_down_is_asked_once_and_can_be_retried()
    {
        var rig = new Rig(new WantedBlueprint { Name = "Arms" }, new WantedBlueprint { Name = "Rifle" }) { Down = true };
        await rig.Vm.LoadMissionsAsync();
        Assert.Single(rig.Asked);
        Assert.True(rig.Vm.NeedsLoad);

        rig.Down = false;
        await rig.Vm.LoadMissionsCommand.ExecuteAsync(null);
        Assert.False(rig.Vm.NeedsLoad);
        Assert.Equal(2, rig.Vm.Givers.Count);
    }

    [Fact]
    public async Task A_search_that_was_cut_off_says_so()
    {
        var found = Enumerable.Range(0, ScWikiClient.MaxBlueprints).Select(i => new ScBlueprint("" + i, "B" + i, null, 1, false)).ToList();
        var vm = new ScBlueprintsViewModel((_, _) => Task.FromResult<IReadOnlyList<ScBlueprint>?>(found), (_, _) => Task.FromResult<IReadOnlyList<ScBlueprintMission>?>([]),
            new OnlineLookups(() => null), _ => { }, new BlueprintCatalog([]), Areas) { Query = "arms" };
        await vm.SearchCommand.ExecuteAsync(null);
        Assert.StartsWith("Only the first 50 matches", vm.SearchStatus);
    }

    [Fact]
    public async Task Long_lists_are_short_until_asked_for()
    {
        var many = Enumerable.Range(0, 8).Select(i => Mission("M" + i, "Foxwell", "Stanton", i, 5, "Arms")).ToList();
        var vm = new ScBlueprintsViewModel((_, _) => Task.FromResult<IReadOnlyList<ScBlueprint>?>([]), (_, _) => Task.FromResult<IReadOnlyList<ScBlueprintMission>?>(many),
            new OnlineLookups(() => null), _ => { }, new BlueprintCatalog([]), Areas);
        vm.Load([new WantedBlueprint { Name = "Arms" }], new OwnedBlueprints([], () => { }));
        await vm.LoadMissionsAsync();
        Assert.True(vm.HasMore);
        Assert.Equal(ScBlueprintsViewModel.ShortList, vm.Givers[0].Missions.Count);
        vm.ShowAll = true;
        Assert.Equal(8, vm.Givers[0].Missions.Count);
    }

    [Fact]
    public void The_game_log_ticks_off_and_saves_the_players_choice()
    {
        var settings = new OrbitOSSettings { WantedBlueprints = [new() { Name = "Demeco \"Sand\" LMG" }] };
        var saves = 0;
        var vm = new StarCitizenViewModel(() => settings, saveSettings: () => saves++) { Clock = () => T0 };
        vm.ApplyLogEvent(new BlueprintReceived(T0, "Something else"));
        Assert.False(settings.WantedBlueprints.Single().Have);
        vm.ApplyLogEvent(new BlueprintReceived(T0, "Demeco “Sand” LMG"));
        Assert.True(settings.WantedBlueprints.Single().Have);
        Assert.Equal(["Something else", "Demeco “Sand” LMG"], settings.OwnedBlueprints.Select(o => o.Name));

        // The same lines are read again at the next start.
        saves = 0;
        vm.ApplyLogEvent(new BlueprintReceived(T0, "Something else"));
        Assert.Equal(0, saves);
    }

    [Fact]
    public void The_players_location_reaches_the_card()
    {
        using var vm = new StarCitizenViewModel(() => new OrbitOSSettings(), () => true);
        vm.Start();
        vm.Refresh();   // the cards follow the location from the first tick on
        for (var i = 0; i < 1000 && !vm.Location.Contains("P3"); i++)
        {
            vm.ShuffleCommand.Execute(null);
            vm.Refresh();
        }
        var first = vm.Blueprints.Givers[0];
        Assert.Equal("Headhunters", first.Giver);
        Assert.Equal([(true, "Can give: Dominance-1 Scattergun"), (false, "Can give: Strife Mass Driver Cannon")], first.Missions.Select(m => (m.Here, m.Rewards)));
    }

    [Fact]
    public void Sample_data_leaves_the_players_choice_alone()
    {
        var settings = new OrbitOSSettings { WantedBlueprints = [new() { Name = "Mine" }] };
        using var vm = new StarCitizenViewModel(() => settings, () => true);
        vm.Start();
        Assert.NotEmpty(vm.Blueprints.Givers);
        vm.Blueprints.RemoveCommand.Execute(vm.Blueprints.Wanted[0]);
        Assert.Equal("Mine", settings.WantedBlueprints.Single().Name);
    }

    [Fact]
    public void Saved_overview_and_session_tabs_gain_the_card_below_contracts_once()
    {
        static DashboardSettings Saved()
        {
            static Workspace Tab(string id) => new()
            {
                Id = id, Name = id,
                Cards = [new CardLayout { Id = "sc.pilot", Order = 0 }, new CardLayout { Id = "sc.contracts", Order = 1 }, new CardLayout { Id = "sc.party", Order = 2 }],
            };
            return new() { ActiveWorkspaceId = "sc-overview", Workspaces = [Tab("sc-overview"), Tab("sc-session")] };
        }
        var settings = new OrbitOSSettings { Dashboard = Saved() };
        var vm = new StarCitizenViewModel(() => settings);
        foreach (var tab in new[] { "sc-overview", "sc-session" })
        {
            vm.WorkspaceTabs.Select(tab, remember: true);
            Assert.Equal(["sc.pilot", "sc.contracts", "sc.reputation", "sc.blueprints", "sc.party"], vm.Cards.Take(5).Select(c => c.Id));
        }

        // Removed from the Session tab by the player: a restart does not bring it back there.
        settings.Dashboard = Saved();
        settings.Dashboard.Workspaces[0].Cards.Add(new CardLayout { Id = "sc.blueprints", Order = 3 });
        var restarted = new StarCitizenViewModel(() => settings);
        restarted.WorkspaceTabs.Select("sc-session", remember: true);
        Assert.DoesNotContain(restarted.Cards, c => c.Id == "sc.blueprints");
    }
}
