using System.Net;
using System.Text;
using System.Text.Json;
using Nexus.Core.Telemetry;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using OrbitOS.App.ViewModels;
using SignalThread.Orbit.GameLog;
using StarCitizen.Community.Uex;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Tests;

/// <summary>The Trade log card: which trades go to UEX by themselves, which wait for the player, and what is sent. No network.</summary>
public sealed class ScTradeLogTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 27, 7, 13, 22, TimeSpan.Zero);
    private static readonly Guid Rmc = new("a0e6c4cf-face-4f52-a020-dfa869607901");
    private static readonly string[] Ashland = ["Pyro", "Pyro V", "Ignis", "Ashland"];
    private static readonly string[] Gateway = ["Nyx", "Pyro Gateway"];

    private sealed class Harness : HttpMessageHandler
    {
        public Harness()
        {
            Settings.UexTradeLog = new() { Enabled = true, TestMode = false, AppToken = "app-token", SecretKey = "secret" };
            var http = new HttpClient(this);
            var uex = new UexClient(null, http);
            var wiki = new ScWikiClient(http);
            Log = new ScTradeLogViewModel(() => Settings.UexTradeLog, () => uex, () => wiki, () => Now);
        }

        public OrbitOSSettings Settings { get; } = new();
        public ScTradeLogViewModel Log { get; }
        public DateTimeOffset Now { get; set; } = T0;
        public bool Offline { get; set; }
        public (HttpStatusCode Status, string Body) Answer { get; set; } = (HttpStatusCode.OK, """{"status":"ok"}""");
        public List<string> Posts { get; } = [];
        public List<Uri> Gets { get; } = [];
        /// <summary>While set, every lookup waits for it, as on a slow connection that does not notice a cancellation.</summary>
        public TaskCompletionSource? HoldGets { get; set; }
        /// <summary>While set, every POST waits for it.</summary>
        public TaskCompletionSource? HoldPosts { get; set; }
        public int CancelledPosts { get; private set; }

        public ScTradeLogEntry Trade(string[] place, bool live = true, bool confirm = true, decimal scu = 28, bool boxes = true, string shop = "SCShop_Trdpst", Guid? id = null)
        {
            var trade = new CommodityTradeRequested(Now, shop, true, 215_908) { ResourceGuid = id ?? Rmc, Scu = scu, ScuMatchesBoxes = boxes };
            Log.Add(trade, place, live);
            if (confirm) Log.Confirm(trade);
            return Log.Entries[0];
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.Method == HttpMethod.Post)
            {
                Posts.Add(await request.Content!.ReadAsStringAsync(ct));
                Assert.Equal("Bearer app-token", request.Headers.GetValues("Authorization").Single());
                Assert.Equal("secret", request.Headers.GetValues("secret-key").Single());
                if (HoldPosts is { } hold) await hold.Task;
                if (ct.IsCancellationRequested) CancelledPosts++;
                return Json(Answer.Body, Answer.Status);
            }
            Gets.Add(request.RequestUri!);
            if (HoldGets is { } gate) await gate.Task;
            if (Offline) return Json("", HttpStatusCode.ServiceUnavailable);
            var path = request.RequestUri!.AbsolutePath;
            if (path.Contains("/api/commodities/", StringComparison.Ordinal))
                return path.EndsWith(Rmc.ToString(), StringComparison.Ordinal)
                    ? Json("""{"data":{"name":"Recycled Material Composite"}}""") : Json("", HttpStatusCode.NotFound);
            return Json(path.Contains("terminals", StringComparison.Ordinal)
                ? """
                  {"status":"ok","data":[
                   {"id":507,"name":"Ashland","type":"commodity","star_system_name":"Pyro","planet_name":"Pyro V","moon_name":"Ignis","outpost_name":"Ashland","is_available_live":1},
                   {"id":742,"name":"Admin - Pyro Gateway","type":"commodity","star_system_name":"Nyx","space_station_name":"Pyro Gateway","is_available_live":1},
                   {"id":743,"name":"Platinum Bay - Pyro Gateway","type":"commodity","star_system_name":"Nyx","space_station_name":"Pyro Gateway","is_available_live":1}]}
                  """
                : """{"status":"ok","data":[{"id":63,"name":"Recycled Material Composite","uuid":null},{"id":44,"name":"Iron","uuid":null}]}""");
        }

        private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK)
            => new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    [Fact]
    public void Off_for_a_new_install_and_starts_in_test_mode()
    {
        var s = JsonSerializer.Deserialize<OrbitOSSettings>("""{ "UexTradeLog": null }""")!.UexTradeLog;
        Assert.False(s.Enabled);
        Assert.True(s.TestMode);
        Assert.False(s.HasKeys);
    }

    [Fact]
    public void Nothing_is_looked_up_or_sent_while_it_is_off()
    {
        var h = new Harness();
        h.Settings.UexTradeLog.Enabled = false;
        h.Log.Add(new CommodityTradeRequested(T0, "s", true, 1) { ResourceGuid = Rmc, Scu = 1, ScuMatchesBoxes = true }, Ashland, true);
        Assert.Empty(h.Log.Entries);
        Assert.Empty(h.Gets);
        Assert.Empty(h.Posts);
    }

    [Theory]
    [InlineData(false, 1, "Added to your UEX trade log.")]
    [InlineData(true, 0, "Sent to UEX as a test.")]
    public void A_certain_trade_is_sent_once_by_itself(bool test, int production, string message)
    {
        var h = new Harness();
        h.Settings.UexTradeLog.TestMode = test;
        var e = h.Trade(Ashland);
        h.Log.Refresh();

        using var sent = JsonDocument.Parse(Assert.Single(h.Posts));
        var r = sent.RootElement;
        Assert.Equal(6, r.EnumerateObject().Count());
        Assert.Equal(production, r.GetProperty("is_production").GetInt32());
        Assert.Equal(507, r.GetProperty("id_terminal").GetInt32());
        Assert.Equal(63, r.GetProperty("id_commodity").GetInt32());
        Assert.Equal("sell", r.GetProperty("operation").GetString());
        Assert.Equal(28, r.GetProperty("scu").GetInt32());
        Assert.Equal(7711m, r.GetProperty("price").GetDecimal());
        Assert.True(e.IsFinished);
        Assert.Equal(message, e.Message);
        Assert.Equal("Sold 28 SCU Recycled Material Composite", e.Title);
    }

    [Fact]
    public void A_trade_the_balance_never_matched_waits_for_the_player()
    {
        var h = new Harness();
        var e = h.Trade(Ashland, confirm: false);
        h.Log.Refresh();
        Assert.False(e.NeedsPlayer);   // still within the time the money may take
        h.Now += ScTradeLogViewModel.ConfirmWindow;
        h.Log.Refresh();
        Assert.True(e.NeedsPlayer);
        Assert.Contains("may not have gone through", e.Message);
        Assert.Empty(h.Posts);

        e.DropCommand.Execute(null);
        Assert.Empty(h.Log.Entries);
        Assert.Empty(h.Posts);
    }

    [Theory]
    [InlineData(false, 28, true, "last known location")]
    [InlineData(true, 28.5, true, "SCU may be off")]
    [InlineData(true, 28, false, "SCU may be off")]
    public async Task An_uncertain_trade_goes_only_when_the_player_sends_it(bool live, double scu, bool boxes, string reason)
    {
        var h = new Harness();
        var e = h.Trade(Ashland, live, scu: (decimal)scu, boxes: boxes);
        Assert.True(e.NeedsPlayer);
        Assert.Contains(reason, e.Message);
        Assert.Empty(h.Posts);
        await e.SendCommand.ExecuteAsync(null);
        Assert.Single(h.Posts);
        Assert.True(e.IsFinished);
    }

    [Fact]
    public async Task Two_terminals_at_one_station_are_the_players_pick_unless_the_shop_is_the_admin_office()
    {
        var h = new Harness();
        Assert.Equal(742, h.Trade(Gateway, shop: "SCShop_Admin_lt_base_g").Terminal?.Id);
        Assert.Single(h.Posts);

        var e = h.Trade(Gateway);
        Assert.Equal([742, 743], e.Terminals.Select(t => t.Id));
        await e.SendCommand.ExecuteAsync(null);
        Assert.Contains("Pick the commodity and the terminal", e.Message);
        Assert.Single(h.Posts);
        e.Terminal = e.Terminals[1];
        await e.SendCommand.ExecuteAsync(null);
        Assert.Equal(2, h.Posts.Count);
        Assert.Contains("743", h.Posts[1]);
    }

    [Fact]
    public void An_unknown_commodity_or_place_is_asked_about()
    {
        var h = new Harness();
        var e = h.Trade(["Stanton", "Nowhere"], id: Guid.NewGuid());
        Assert.Null(e.Commodity);
        Assert.Null(e.Terminal);
        Assert.Equal(2, e.Commodities.Count);
        Assert.Equal(3, e.Terminals.Count);
        Assert.Contains("the commodity isn't known", e.Message);
        Assert.Contains("pick the terminal", e.Message);
        Assert.Empty(h.Posts);
    }

    [Fact]
    public async Task Lists_that_did_not_load_are_tried_again_on_send()
    {
        var h = new Harness { Offline = true };
        var e = h.Trade(Ashland);
        Assert.Contains("could not be loaded", e.Message);
        h.Offline = false;
        await e.SendCommand.ExecuteAsync(null);
        Assert.Single(h.Posts);
        Assert.True(e.IsFinished);
    }

    [Fact]
    public void A_missing_answer_is_never_resent_by_itself()
    {
        var h = new Harness { Answer = (HttpStatusCode.BadGateway, "") };
        var e = h.Trade(Ashland);
        for (var i = 0; i < 5; i++) { h.Now += TimeSpan.FromMinutes(5); h.Log.Refresh(); }
        Assert.Single(h.Posts);
        Assert.True(e.NeedsPlayer);
        Assert.Contains("may have been saved", e.Message);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "invalid_secret_key", "secret key")]
    [InlineData(HttpStatusCode.OK, "user_not_verified", "RSI account verified")]
    [InlineData(HttpStatusCode.Unauthorized, "unauthorized", "app token")]
    [InlineData(HttpStatusCode.BadRequest, "terminal_not_found", "terminal_not_found")]
    public void A_refusal_says_what_to_fix(HttpStatusCode code, string status, string expected)
    {
        var h = new Harness { Answer = (code, $$"""{"status":"{{status}}"}""") };
        Assert.Contains(expected, h.Trade(Ashland).Message);
    }

    [Fact]
    public void Missing_keys_are_asked_for()
    {
        var h = new Harness();
        h.Settings.UexTradeLog.SecretKey = " ";
        Assert.Contains("keys are missing", h.Trade(Ashland).Message);
        h.Log.Refresh();
        Assert.Contains("secret key in Settings", h.Log.Status);

        // Not "add your keys" when they may well be there.
        h.Settings.UexTradeLog.SecretKeyUnreadable = true;
        Assert.Contains("can't be read", h.Trade(Ashland).Message);
        h.Log.Refresh();
        Assert.Contains("unlock your keyring", h.Log.Status);
        Assert.Empty(h.Posts);
    }

    [Theory]
    [InlineData("Agricium (Ore)", "Agricium (Raw)", true)]
    [InlineData("CK13-GID Seed Blend", "CK13 GID Seed Blend", true)]
    [InlineData("Agricium (Ore)", "Agricium", false)]
    public void Wiki_and_uex_names_match_loosely(string wiki, string uex, bool same)
        => Assert.Equal(same, ScTradeLogViewModel.SameCommodity(wiki, uex));

    [Fact]
    public async Task Sample_trades_are_never_sent()
    {
        var h = new Harness();
        h.Log.ShowSample(ScSampleTradeMarket.Terminals, T0);
        foreach (var e in h.Log.Entries.ToList()) await e.SendCommand.ExecuteAsync(null);
        h.Log.Refresh();
        Assert.Empty(h.Gets);
        Assert.Empty(h.Posts);
    }

    [Fact]
    public void Only_trades_made_while_OrbitOS_runs_are_taken_from_the_log()
    {
        var h = new Harness();
        h.Settings.GameLogPath = Path.Combine(Path.GetTempPath(), "no-such-Game.log");
        h.Settings.TelemetryPort = 1;
        using var vm = new StarCitizenViewModel(() => h.Settings) { Clock = () => T0, TradeLog = h.Log };
        vm.Start();
        vm.ApplyLogEvent(new CommodityTradeRequested(T0.AddMinutes(-1), "s", true, 215_908) { ResourceGuid = Rmc, Scu = 28, ScuMatchesBoxes = true });
        Assert.Empty(h.Log.Entries);
        vm.ApplyLogEvent(new CommodityTradeRequested(T0.AddMinutes(1), "s", true, 215_908) { ResourceGuid = Rmc, Scu = 28, ScuMatchesBoxes = true });
        Assert.Single(h.Log.Entries);
        vm.Refresh();
        Assert.True(vm.HasTradeLog);
    }

    /// <summary>What can end a trade that was confirmed while its lookups are still running.</summary>
    public enum End { Clear, Drop, Stop }

    [Theory]
    [InlineData(End.Clear)]
    [InlineData(End.Drop)]
    [InlineData(End.Stop)]
    public void A_trade_discarded_during_its_lookup_is_never_sent(End end)
    {
        var h = new Harness { HoldGets = new() };
        var e = h.Trade(Ashland);

        if (end == End.Clear) h.Log.Clear();
        else if (end == End.Drop) e.DropCommand.Execute(null);
        else h.Log.Stop();
        h.HoldGets.SetResult();
        h.HoldGets = null;
        h.Log.Refresh();

        Assert.Empty(h.Posts);
        Assert.Single(h.Gets);   // the one already on its way; the commodity name and the terminals are not asked for
        if (end == End.Stop) Assert.True(e.NeedsPlayer);
        else Assert.Empty(h.Log.Entries);
    }

    [Fact]
    public async Task Turning_the_trade_log_off_during_a_lookup_ends_the_requests_and_sends_nothing()
    {
        var h = new Harness { HoldGets = new() };
        var e = h.Trade(Ashland);

        h.Settings.UexTradeLog.Enabled = false;
        h.HoldGets.SetResult();
        h.Log.Refresh();
        await e.SendCommand.ExecuteAsync(null);

        Assert.Single(h.Gets);
        Assert.Empty(h.Posts);
        Assert.True(e.NeedsPlayer);
        Assert.Contains("trade log is off", e.Message);
    }

    [Fact]
    public async Task A_trade_asked_about_after_a_stop_can_still_be_sent_by_hand()
    {
        var h = new Harness { HoldGets = new() };
        var e = h.Trade(Ashland);
        h.Log.Stop();
        h.HoldGets.SetResult();

        await e.SendCommand.ExecuteAsync(null);

        Assert.Single(h.Posts);
        Assert.True(e.IsFinished);
    }

    [Fact]
    public void A_trade_on_its_way_to_UEX_is_neither_cancelled_nor_sent_again()
    {
        var h = new Harness { HoldPosts = new() };
        var e = h.Trade(Ashland);
        Assert.Single(h.Posts);

        h.Log.Stop();
        h.Log.Refresh();
        h.HoldPosts.SetResult();
        h.Log.Refresh();

        Assert.Single(h.Posts);
        Assert.Equal(0, h.CancelledPosts);
        Assert.True(e.IsFinished);
    }
}
