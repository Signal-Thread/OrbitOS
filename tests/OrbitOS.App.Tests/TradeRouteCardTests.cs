using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using StarCitizen.Community.Uex;

namespace OrbitOS.App.Tests;

/// <summary>The Trade routes card: fields that follow the game, and the planned route as shown.</summary>
public class TradeRouteCardTests
{
    private static StarCitizenViewModel Sample(Func<bool>? dev = null)
    {
        var vm = new StarCitizenViewModel(() => new OrbitOSSettings { GameLogPath = Path.Combine(Path.GetTempPath(), "no-such-Game.log"), TelemetryPort = 1 }, dev ?? (() => true));
        vm.Start();
        vm.Refresh();
        return vm;
    }

    [Fact]
    public async Task Sample_market_gives_a_loop_wherever_the_sample_player_is()
    {
        using var vm = Sample();
        for (var i = 0; i < 20; i++)
        {
            vm.ShuffleCommand.Execute(null);
            vm.Refresh();
            await vm.TradeRoutes.FindCommand.ExecuteAsync(null);
            if (vm.TradeRoutes.Loop.Count == 0) { Assert.StartsWith("No profitable route", vm.TradeRoutes.Status); continue; }   // Pyro has one sample market
            Assert.StartsWith("Loop: repeat these", vm.TradeRoutes.LoopTitle);
            Assert.Equal(vm.TradeRoutes.Travel.Length == 0, vm.TradeRoutes.Status.StartsWith("Starting at", StringComparison.Ordinal));
            Assert.False(vm.TradeRoutes.Busy);
        }
    }

    [Fact]
    public void Typed_values_are_kept_while_untouched_ones_follow_the_game()
    {
        using var vm = Sample();
        Assert.Equal("96", vm.TradeRoutes.Cargo);
        Assert.NotEqual("", vm.TradeRoutes.Budget);
        vm.TradeRoutes.Cargo = "32";
        vm.ShuffleCommand.Execute(null);
        vm.Refresh();
        Assert.Equal("32", vm.TradeRoutes.Cargo);
        Assert.Equal(vm.Balance, vm.TradeRoutes.Budget + " aUEC");
    }

    [Fact]
    public async Task Bad_fields_say_what_to_fix()
    {
        using var vm = Sample();
        vm.TradeRoutes.MaxLegs = "9";
        await vm.TradeRoutes.FindCommand.ExecuteAsync(null);
        Assert.Contains("from 2 to 6", vm.TradeRoutes.Status);
        vm.TradeRoutes.Cargo = "lots";
        await vm.TradeRoutes.FindCommand.ExecuteAsync(null);
        Assert.StartsWith("Enter your cargo space", vm.TradeRoutes.Status);
        Assert.Empty(vm.TradeRoutes.Loop);
    }

    [Fact]
    public async Task Leaving_developer_mode_drops_the_sample_route_and_lookups_stay_opt_in()
    {
        var dev = true;
        using var vm = Sample(() => dev);
        await vm.TradeRoutes.FindCommand.ExecuteAsync(null);
        dev = false;
        vm.Refresh();
        Assert.Empty(vm.TradeRoutes.Loop);
        Assert.Equal("", vm.TradeRoutes.LoopTitle);
        Assert.Equal("", vm.TradeRoutes.Cargo);
        await vm.TradeRoutes.FindCommand.ExecuteAsync(null);
        Assert.Equal("Online lookups are off in Settings.", vm.TradeRoutes.Status);
    }

    [Fact]
    public async Task Saving_settings_with_developer_mode_off_drops_the_sample_route()
    {
        var dev = true;
        using var vm = Sample(() => dev);
        await vm.TradeRoutes.FindCommand.ExecuteAsync(null);
        // Saving settings restarts the feeds before the next refresh can notice the switch.
        dev = false;
        vm.Stop();
        vm.Start();
        Assert.Empty(vm.TradeRoutes.Loop);
        Assert.Equal("", vm.TradeRoutes.LoopTitle);
        Assert.Equal("", vm.TradeRoutes.Cargo);
    }

    [Fact]
    public async Task Armistice_choice_is_saved_and_kept_to()
    {
        var settings = new OrbitOSSettings { GameLogPath = Path.Combine(Path.GetTempPath(), "no-such-Game.log"), TelemetryPort = 1 };
        var saves = 0;
        using var vm = new StarCitizenViewModel(() => settings, () => true, saveSettings: () => saves++);
        vm.Start();
        vm.Refresh();
        vm.TradeRoutes.StayInSystem = false;   // Checkmate in Pyro pays best in the sample market, and has no armistice
        vm.TradeRoutes.ArmisticeOnly = true;
        Assert.True(settings.TradeArmisticeOnly);
        Assert.Equal(1, saves);
        await vm.TradeRoutes.FindCommand.ExecuteAsync(null);
        Assert.NotEmpty(vm.TradeRoutes.Loop);
        Assert.DoesNotContain(vm.TradeRoutes.LeadIn.Concat(vm.TradeRoutes.Loop), l => l.Route.Contains("Checkmate", StringComparison.Ordinal));

        var checkmate = ScSampleTradeMarket.Terminals[4];
        vm.TradeRoutes.Show(new UexRoutePlan(checkmate, ScSampleTradeMarket.Terminals[0], [], [new(checkmate, checkmate, null, 0, 0, 0)]), new UexRouteRequest(96, 1) { Location = ["Stanton"], ArmisticeOnly = true });
        Assert.Equal("Checkmate isn't listed as an armistice zone, so start with a jump.", vm.TradeRoutes.Status);
    }

    [Fact]
    public async Task Changing_the_armistice_choice_drops_a_route_planned_without_it()
    {
        using var vm = Sample();
        await vm.TradeRoutes.FindCommand.ExecuteAsync(null);
        vm.TradeRoutes.Cargo = "32";
        vm.TradeRoutes.ArmisticeOnly = true;
        AssertDropped();

        // The same while a search for unrestricted routes is still running: its answer must not appear.
        vm.TradeRoutes.ArmisticeOnly = false;
        var switched = false;
        vm.TradeRoutes.PropertyChanged += (_, e) =>
        {
            if (switched || e.PropertyName != nameof(vm.TradeRoutes.Status) || vm.TradeRoutes.Status != "Planning…") return;
            switched = true;
            vm.TradeRoutes.ArmisticeOnly = true;
        };
        await vm.TradeRoutes.FindCommand.ExecuteAsync(null);
        Assert.True(switched);
        AssertDropped();

        void AssertDropped()
        {
            Assert.Empty(vm.TradeRoutes.LeadIn);
            Assert.Empty(vm.TradeRoutes.Loop);
            Assert.Equal("", vm.TradeRoutes.Travel + vm.TradeRoutes.LoopTitle);
            Assert.False(vm.TradeRoutes.Busy);
            Assert.Contains("Find trade routes again", vm.TradeRoutes.Status);
            Assert.Equal("", vm.TradeRoutes.PlannedFor);
            Assert.Equal("32", vm.TradeRoutes.Cargo);
            Assert.NotEqual("", vm.TradeRoutes.Budget);
        }
    }

    [Theory]
    [InlineData(400d, 0.5, "400 SCU in stock, reported within the hour")]
    [InlineData(1_200d, 5d, "1,200 SCU in stock, reported 5 h ago")]
    [InlineData(null, 80d, "Stock not known, price reported 3 days ago")]
    [InlineData(null, null, "")]
    public void Stock_reports_show_their_age(double? stock, double? hours, string text)
        => Assert.Equal(text, ScTradeRoutesViewModel.StockReport(stock, hours is { } h ? TimeSpan.FromHours(h) : null));

    [Theory]
    [InlineData("RR_P3_LEO", "Pyro", "RR P3 LEO")]
    [InlineData("Outpost_OLP_Pyro2_Ashgrove", "Pyro", "Outpost OLP Pyro2 Ashgrove")]
    [InlineData("Stanton1_Lorville", "Stanton", "Stanton1 Lorville")]
    [InlineData("RR_HUR_LEO", "Stanton", "RR HUR LEO")]
    [InlineData("RR_JP_StantonPyro", null, "RR JP StantonPyro")]
    [InlineData("Somewhere_New", null, "Somewhere New")]
    public void A_log_code_gives_the_star_system_when_it_tells(string code, string? system, string name)
    {
        var location = StarCitizenViewModel.TradeLocation(code);
        Assert.Equal(system is null ? [name] : [system, name], location);
        Assert.Equal(system, UexRoutePlanner.FindSystem(ScSampleTradeMarket.Terminals, location));
    }

    [Fact]
    public void The_route_reads_jump_then_trades_then_loop()
    {
        using var vm = Sample();
        var (a, b, c) = (ScSampleTradeMarket.Terminals[2], ScSampleTradeMarket.Terminals[0], ScSampleTradeMarket.Terminals[3]);
        vm.TradeRoutes.Show(new UexRoutePlan(null, a,
            [new(a, b, "Laranite", 96, 2_500, 3_100)],
            [new(b, c, "Agricium", 96, 2_100, 2_550), new(c, b, null, 0, 0, 0)]), new UexRouteRequest(96, 1) { Location = ["Stanton"] });
        Assert.Equal("Jump to Everus Harbor (Hurston)", vm.TradeRoutes.Travel);
        Assert.Equal(new TradeLegLine("1. Everus Harbor → Area18 (ArcCorp)", "Buy 96 SCU Laranite at 2,500, sell at 3,100", "+57,600 aUEC"), Assert.Single(vm.TradeRoutes.LeadIn));
        Assert.Equal("Loop: repeat these 2 trips · +43,200 aUEC a lap", vm.TradeRoutes.LoopTitle);
        Assert.Equal("", vm.TradeRoutes.Loop[1].Profit);
    }

    /// <summary>The card on its own, with a market whose answers the test can hold back.</summary>
    private sealed class Rig
    {
        public string? Blocked { get; set; }
        public TaskCompletionSource? Hold { get; set; }
        public bool LegalityKnown { get; set; } = true;
        public HashSet<int> Illegal { get; } = [];
        public List<string> Asked { get; } = [];
        public ScTradeRoutesViewModel Vm { get; }

        public Rig()
        {
            Vm = new ScTradeRoutesViewModel(new ScTradeRouteLookups(
                    async _ => { Asked.Add("prices"); if (Hold is { } hold) await hold.Task; return ScSampleTradeMarket.Prices; },
                    _ => { Asked.Add("terminals"); return Task.FromResult(ScSampleTradeMarket.Terminals); },
                    (terminals, _) => { Asked.Add("places"); return Task.FromResult<IReadOnlyList<UexTerminal>?>(terminals); },
                    _ => { Asked.Add("goods"); return Task.FromResult<IReadOnlySet<int>?>(LegalityKnown ? Illegal : null); }),
                new OnlineLookups(() => Blocked), false, _ => { }, () => { }, () => DateTimeOffset.UnixEpoch);
            Vm.Follow(["Stanton", "ArcCorp", "Area18"], 96, 1_000_000);
        }

        public Task Find() => Vm.FindCommand.ExecuteAsync(null);
        public bool HasRoute => Vm.Loop.Count > 0;
    }

    public static TheoryData<string, Action<ScTradeRoutesViewModel>> Choices => new()
    {
        { "Your cargo space", vm => vm.Cargo = "8" },
        { "Your budget", vm => vm.Budget = "5000" },
        { "The number of trips", vm => vm.MaxLegs = "2" },
        { "The star system choice", vm => vm.StayInSystem = false },
        { "The armistice choice", vm => vm.ArmisticeOnly = true },
        { "The illegal goods choice", vm => vm.IncludeIllegal = true },
    };

    [Theory]
    [MemberData(nameof(Choices), DisableDiscoveryEnumeration = true)]
    public async Task Changing_any_choice_during_a_search_ends_it(string what, Action<ScTradeRoutesViewModel> change)
    {
        var rig = new Rig { Hold = new() };
        var search = rig.Find();
        change(rig.Vm);
        Assert.False(rig.Vm.Busy);
        rig.Hold.SetResult();
        await search;

        Assert.False(rig.HasRoute);
        Assert.Equal(["prices"], rig.Asked);
        Assert.Equal(what + " changed: press Find trade routes again.", rig.Vm.Status);
    }

    [Theory]
    [MemberData(nameof(Choices), DisableDiscoveryEnumeration = true)]
    public async Task Changing_any_choice_later_marks_the_route_or_drops_it(string what, Action<ScTradeRoutesViewModel> change)
    {
        var rig = new Rig();
        await rig.Find();
        Assert.True(rig.HasRoute);
        change(rig.Vm);

        Assert.Contains(what + " changed: press Find trade routes again.", rig.Vm.Status);
        // One that may break the new choice must not stay.
        Assert.Equal(!what.EndsWith("choice", StringComparison.Ordinal), rig.HasRoute);
        Assert.Equal(rig.HasRoute, rig.Vm.Status.StartsWith("This route is out of date.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_game_going_on_during_a_search_does_not_change_what_it_plans_for()
    {
        var rig = new Rig { Hold = new() };
        var search = rig.Find();
        rig.Vm.Follow(["Stanton", "Hurston", "Lorville"], 8, 5_000);
        rig.Hold.SetResult();
        await search;

        Assert.True(rig.HasRoute);
        Assert.Equal("Planned for 96 SCU, 1,000,000 aUEC and up to 4 trips, from Area18.", rig.Vm.PlannedFor);
        Assert.StartsWith("Starting at Area18", rig.Vm.Status);
        Assert.Equal("8", rig.Vm.Cargo);
    }

    [Fact]
    public async Task Unknown_legality_plans_nothing_unless_the_player_includes_illegal_goods()
    {
        var rig = new Rig { LegalityKnown = false };
        await rig.Find();
        Assert.False(rig.HasRoute);
        Assert.Contains("which goods are illegal", rig.Vm.Status);

        rig.Vm.IncludeIllegal = true;
        rig.Asked.Clear();
        await rig.Find();
        Assert.True(rig.HasRoute);
        Assert.DoesNotContain("goods", rig.Asked);
    }

    [Fact]
    public async Task Illegal_goods_are_left_out()
    {
        var rig = new Rig();
        rig.Illegal.UnionWith([1, 2, 3]);
        await rig.Find();
        Assert.DoesNotContain(rig.Vm.LeadIn.Concat(rig.Vm.Loop), l => l.Trade.Contains("Laranite", StringComparison.Ordinal) || l.Trade.Contains("Agricium", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Turning_lookups_off_during_a_search_stops_the_requests()
    {
        var rig = new Rig { Hold = new() };
        var search = rig.Find();
        rig.Blocked = "Off.";
        rig.Hold.SetResult();
        await search;

        Assert.Equal((false, false, "Off."), (rig.HasRoute, rig.Vm.Busy, rig.Vm.Status));
        Assert.Equal(["prices"], rig.Asked);
    }
}
