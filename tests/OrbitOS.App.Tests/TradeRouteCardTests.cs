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
            await vm.FindTradeRoutesCommand.ExecuteAsync(null);
            if (vm.TradeLoop.Count == 0) { Assert.StartsWith("No profitable route", vm.TradeStatus); continue; }   // Pyro has one sample market
            Assert.StartsWith("Loop: repeat these", vm.TradeLoopTitle);
            Assert.Equal(vm.TradeTravel.Length == 0, vm.TradeStatus.StartsWith("Starting at", StringComparison.Ordinal));
            Assert.False(vm.TradeBusy);
        }
    }

    [Fact]
    public void Typed_values_are_kept_while_untouched_ones_follow_the_game()
    {
        using var vm = Sample();
        Assert.Equal("96", vm.TradeCargo);
        Assert.NotEqual("", vm.TradeBudget);
        vm.TradeCargo = "32";
        vm.ShuffleCommand.Execute(null);
        vm.Refresh();
        Assert.Equal("32", vm.TradeCargo);
        Assert.Equal(vm.Balance, vm.TradeBudget + " aUEC");
    }

    [Fact]
    public async Task Bad_fields_say_what_to_fix()
    {
        using var vm = Sample();
        vm.TradeMaxLegs = "9";
        await vm.FindTradeRoutesCommand.ExecuteAsync(null);
        Assert.Contains("from 2 to 6", vm.TradeStatus);
        vm.TradeCargo = "lots";
        await vm.FindTradeRoutesCommand.ExecuteAsync(null);
        Assert.StartsWith("Enter your cargo space", vm.TradeStatus);
        Assert.Empty(vm.TradeLoop);
    }

    [Fact]
    public async Task Leaving_developer_mode_drops_the_sample_route_and_lookups_stay_opt_in()
    {
        var dev = true;
        using var vm = Sample(() => dev);
        await vm.FindTradeRoutesCommand.ExecuteAsync(null);
        dev = false;
        vm.Refresh();
        Assert.Empty(vm.TradeLoop);
        Assert.Equal("", vm.TradeLoopTitle);
        Assert.Equal("", vm.TradeCargo);
        await vm.FindTradeRoutesCommand.ExecuteAsync(null);
        Assert.Equal("Online lookups are off in Settings.", vm.TradeStatus);
    }

    [Fact]
    public async Task Saving_settings_with_developer_mode_off_drops_the_sample_route()
    {
        var dev = true;
        using var vm = Sample(() => dev);
        await vm.FindTradeRoutesCommand.ExecuteAsync(null);
        // Saving settings restarts the feeds before the next refresh can notice the switch.
        dev = false;
        vm.Stop();
        vm.Start();
        Assert.Empty(vm.TradeLoop);
        Assert.Equal("", vm.TradeLoopTitle);
        Assert.Equal("", vm.TradeCargo);
    }

    [Fact]
    public async Task Armistice_choice_is_saved_and_kept_to()
    {
        var settings = new OrbitOSSettings { GameLogPath = Path.Combine(Path.GetTempPath(), "no-such-Game.log"), TelemetryPort = 1 };
        var saves = 0;
        using var vm = new StarCitizenViewModel(() => settings, () => true, saveSettings: () => saves++);
        vm.Start();
        vm.Refresh();
        vm.TradeStayInSystem = false;   // Checkmate in Pyro pays best in the sample market, and has no armistice
        vm.TradeArmisticeOnly = true;
        Assert.True(settings.TradeArmisticeOnly);
        Assert.Equal(1, saves);
        await vm.FindTradeRoutesCommand.ExecuteAsync(null);
        Assert.NotEmpty(vm.TradeLoop);
        Assert.DoesNotContain(vm.TradeLeadIn.Concat(vm.TradeLoop), l => l.Route.Contains("Checkmate", StringComparison.Ordinal));

        var checkmate = ScSampleTradeMarket.Terminals[4];
        vm.ShowTradeRoute(new UexRoutePlan(checkmate, ScSampleTradeMarket.Terminals[0], [], [new(checkmate, checkmate, null, 0, 0, 0)]), true, armisticeOnly: true);
        Assert.Equal("Checkmate isn't listed as an armistice zone, so start with a jump.", vm.TradeStatus);
    }

    [Fact]
    public async Task Changing_the_armistice_choice_drops_a_route_planned_without_it()
    {
        using var vm = Sample();
        await vm.FindTradeRoutesCommand.ExecuteAsync(null);
        vm.TradeCargo = "32";
        vm.TradeArmisticeOnly = true;
        AssertDropped();

        // The same while a search for unrestricted routes is still running: its answer must not appear.
        vm.TradeArmisticeOnly = false;
        var switched = false;
        vm.PropertyChanged += (_, e) =>
        {
            if (switched || e.PropertyName != nameof(vm.TradeStatus) || vm.TradeStatus != "Planning…") return;
            switched = true;
            vm.TradeArmisticeOnly = true;
        };
        await vm.FindTradeRoutesCommand.ExecuteAsync(null);
        Assert.True(switched);
        AssertDropped();

        void AssertDropped()
        {
            Assert.Empty(vm.TradeLeadIn);
            Assert.Empty(vm.TradeLoop);
            Assert.Equal("", vm.TradeTravel + vm.TradeLoopTitle);
            Assert.False(vm.TradeBusy);
            Assert.Contains("Find trade routes again", vm.TradeStatus);
            Assert.Equal("32", vm.TradeCargo);
            Assert.NotEqual("", vm.TradeBudget);
        }
    }

    [Theory]
    [InlineData(400d, 0.5, "400 SCU in stock, reported within the hour")]
    [InlineData(1_200d, 5d, "1,200 SCU in stock, reported 5 h ago")]
    [InlineData(null, 80d, "Stock not known, price reported 3 days ago")]
    [InlineData(null, null, "")]
    public void Stock_reports_show_their_age(double? stock, double? hours, string text)
        => Assert.Equal(text, StarCitizenViewModel.StockReport(stock, hours is { } h ? TimeSpan.FromHours(h) : null));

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
        vm.ShowTradeRoute(new UexRoutePlan(null, a,
            [new(a, b, "Laranite", 96, 2_500, 3_100)],
            [new(b, c, "Agricium", 96, 2_100, 2_550), new(c, b, null, 0, 0, 0)]), locationKnown: true);
        Assert.Equal("Jump to Everus Harbor (Hurston)", vm.TradeTravel);
        Assert.Equal(new TradeLegLine("1. Everus Harbor → Area18 (ArcCorp)", "Buy 96 SCU Laranite at 2,500, sell at 3,100", "+57,600 aUEC"), Assert.Single(vm.TradeLeadIn));
        Assert.Equal("Loop: repeat these 2 trips · +43,200 aUEC a lap", vm.TradeLoopTitle);
        Assert.Equal("", vm.TradeLoop[1].Profit);
    }
}
