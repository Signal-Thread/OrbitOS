using Nexus.UI.Telemetry;
using OrbitOS.App.Resources;
using OrbitOS.App.Settings;
using OrbitOS.App.Telemetry;
using OrbitOS.App.ViewModels;
using OrbitOS.App.Views;

namespace OrbitOS.App.Tests;

/// <summary>
/// OrbitOS's usage statistics: off until the player agrees, and only about OrbitOS itself. The Star Citizen Developer
/// Terms (section 5) keep telemetry on the player's device, so nothing read from the game may be in them.
/// </summary>
public class UsageStatsTests
{
    private readonly List<UsageStats.Metric> _sent = new();

    private UsageStats Usage() => new(() => true, _sent.Add);

    private StarCitizenViewModel Sample()
    {
        var vm = new StarCitizenViewModel(
            () => new OrbitOSSettings { GameLogPath = Path.Combine(Path.GetTempPath(), "no-such-Game.log"), TelemetryPort = 1 },
            () => true, usage: Usage());
        vm.Start();
        vm.Refresh();
        return vm;
    }

    [Fact]
    public void Off_and_unasked_for_a_new_install()
    {
        Assert.Null(new OrbitOSSettings().UsageStatsEnabled);
        using var crash = new CrashReporting();
        Assert.False(crash.TryStart(new OrbitOSSettings { UsageStatsEnabled = false }));
        Assert.False(crash.IsUsageActive);
    }

    [Fact]
    public void Launch_reports_only_on_off_states()
    {
        var settings = new OrbitOSSettings { UseCommunityData = true, TelemetryPassphrase = "secret" };

        Usage().ReportLaunch(FeatureStates.Capture(settings));

        var m = Assert.Single(_sent);
        Assert.Equal("app.launch", m.Name);
        Assert.All(m.Attributes, a => Assert.IsType<bool>(a.Value));
        Assert.Equal(true, m.Attributes.Single(a => a.Key == "feature.online_lookups").Value);
        Assert.Equal(false, m.Attributes.Single(a => a.Key == "feature.overlay").Value);
    }

    [Fact]
    public async Task A_trade_route_search_is_counted_without_where_or_what()
    {
        using var vm = Sample();

        await vm.TradeRoutes.FindCommand.ExecuteAsync(null);

        var m = Assert.Single(_sent);
        Assert.Equal("trade.route", m.Name);
        Assert.Empty(m.Attributes);
    }

    [Fact]
    public async Task A_search_that_does_not_run_is_not_counted()
    {
        using var vm = Sample();
        vm.TradeRoutes.Cargo = "lots";

        await vm.TradeRoutes.FindCommand.ExecuteAsync(null);

        Assert.Empty(_sent);
    }

    [Fact]
    public async Task Getting_prices_counts_the_card_and_not_the_material()
    {
        using var vm = Sample();

        await vm.MiningMarket.GetPricesCommand.ExecuteAsync(null);
        await vm.SalvageMarket.GetPricesCommand.ExecuteAsync(null);

        Assert.All(_sent, m => Assert.Equal("market.prices", m.Name));
        Assert.Equal(["mining", "salvage"], _sent.Select(m => Assert.Single(m.Attributes)).Select(a => a.Value));
    }

    [Fact]
    public void Playing_the_game_counts_nothing()
    {
        using var vm = Sample();
        for (var i = 0; i < 20; i++)
        {
            vm.ShuffleCommand.Execute(null);
            vm.Refresh();
        }
        Assert.Empty(_sent);
    }

    [Fact]
    public void The_player_is_told_what_is_and_is_not_sent()
    {
        Assert.Contains("usage statistics", StarCitizenStrings.ModeDisclosure);
        Assert.Contains("install id", ConsentPrompts.UsageStats.Sent);
        Assert.Contains("telemetry", ConsentPrompts.UsageStats.NeverSent);
        Assert.Contains("Game.log", ConsentPrompts.UsageStats.NeverSent);
    }

    /// <summary>The ship class that is looked up can come from telemetry, so the prompt may not rule telemetry out.</summary>
    [Fact]
    public void The_lookups_prompt_does_not_say_that_nothing_from_telemetry_is_sent()
    {
        Assert.Contains("ship's class name", ConsentPrompts.CommunityData.Sent);
        Assert.DoesNotContain("Your telemetry", ConsentPrompts.CommunityData.NeverSent);
        Assert.Contains("Anything else from your telemetry or Game.log", ConsentPrompts.CommunityData.NeverSent);
    }

    /// <summary>What the player picked is not sent, only whether any place is shown.</summary>
    [Theory]
    [InlineData(DiscordLocationDetail.Off, false)]
    [InlineData(DiscordLocationDetail.StarSystem, true)]
    [InlineData(DiscordLocationDetail.Planet, true)]
    [InlineData(DiscordLocationDetail.ExactPlace, true)]
    public void The_Discord_location_is_reported_as_on_or_off(DiscordLocationDetail detail, bool on)
    {
        var settings = new OrbitOSSettings();
        settings.Discord.LocationDetail = detail;

        var features = FeatureStates.Capture(settings);

        Assert.Equal(on, features["discord_show_location"]);
        Assert.Equal(["discord_presence", "discord_show_handle", "discord_show_location"], features.Keys.Where(k => k.StartsWith("discord", StringComparison.Ordinal)));
    }
}
