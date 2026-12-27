using SignalThread.Orbit.GameLog;

namespace SignalThread.Orbit.GameLog.Tests;

/// <summary>Lines shaped like a real LIVE Game.log (ids and addresses replaced) that used to give duplicate events.</summary>
public class ParserDedupeTests
{
    private static List<GameLogEvent> Feed(params string[] lines)
    {
        var p = new GameLogParser();
        return lines.SelectMany(p.Feed).ToList();
    }

    [Fact]
    public void Handle_on_every_channel_line_is_one_login()
    {
        var ev = Feed(
            "<2026-12-15T05:51:39.564Z> [Notice] <Legacy login response> [CIG-net] User Login Success - Handle[Pilot] - Time[1] [Team_GameServices][Login]",
            "<2026-12-15T05:51:41.227Z> [Notice] <Expect Incoming Connection> session=abc node_id=0 nickname=\"Pilot\" playerGEID=1 [Team_Network]",
            "<2026-12-15T05:51:41.227Z> [Notice] <Channel Created> map=\"megamap\" session=abc nickname=\"Pilot\" playerGEID=1 [Team_Network]",
            "<2026-12-15T05:51:41.236Z> [Notice] <Channel Connection Complete> session=abc nickname=\"Pilot\" playerGEID=1 [Team_Network]");
        Assert.Single(ev.OfType<PlayerLoggedIn>());
    }

    [Fact]
    public void A_different_handle_is_still_reported()
    {
        var ev = Feed(
            "<2026-12-15T05:51:41.227Z> [Notice] <Channel Created> nickname=\"Pilot\" playerGEID=1 [Team_Network]",
            "<2026-12-15T05:51:42.227Z> [Notice] <Channel Created> nickname=\"Other\" playerGEID=2 [Team_Network]");
        Assert.Equal(["Pilot", "Other"], ev.OfType<PlayerLoggedIn>().Select(e => e.Handle));
    }

    [Fact]
    public void File_and_product_version_are_one_event()
    {
        var ev = Feed(
            "<2026-12-15T05:51:23.472Z> FileVersion: 4.10.201.48085",
            "<2026-12-15T05:51:23.472Z> ProductVersion: 4.10.201.48085");
        Assert.Equal("4.10.201.48085", ev.OfType<GameVersionDetected>().Single().Version);
    }

    [Fact]
    public void Front_end_loopback_teardown_is_not_a_disconnect()
    {
        var ev = Feed(
            "<2026-12-15T05:51:57.805Z> [Notice] <Channel Disconnected> cause=30010 reason=\"Nub destroyed\" frame=866 isRemote=0 viewState=eCVS_InGame map=\"megamap\" gamerules=\"SC_Frontend\" hostType=\"Replicant\" remoteAddr=<local>:12300 localAddr=<local>:16 [Team_Network]",
            "<2026-12-15T05:51:57.806Z> [Notice] <Channel Disconnected> cause=30010 reason=\"Nub destroyed\" frame=866 isRemote=0 viewState=eCVS_InGame map=\"megamap\" gamerules=\"SC_Frontend\" hostType=\"GameClient\" remoteAddr=<local>:16 localAddr=<local>:12300 [Team_Network]");
        Assert.Empty(ev.OfType<Disconnected>());
    }

    [Fact]
    public void A_server_disconnect_on_two_channels_is_one_event()
    {
        var ev = Feed(
            "<2026-12-15T07:00:00.000Z> [Notice] <Channel Disconnected> cause=30016 reason=\"x\" isRemote=0 hostType=\"Replicant\" remoteAddr=10.0.0.1:1 [Team_Network]",
            "<2026-12-15T07:00:00.010Z> [Notice] <Channel Disconnected> cause=30016 reason=\"x\" isRemote=0 hostType=\"GameClient\" remoteAddr=10.0.0.1:1 [Team_Network]");
        Assert.Single(ev.OfType<Disconnected>());
    }

    [Fact]
    public void A_new_log_reports_the_handle_again()
    {
        var p = new GameLogParser();
        var login = "<2026-12-15T05:51:41.227Z> [Notice] <Channel Created> nickname=\"Pilot\" playerGEID=1 [Team_Network]";
        var first = p.Feed(login).Concat(p.Feed("<2026-12-15T06:00:00.000Z> Log started on Tue Dec 15")).Concat(p.Feed(login));
        Assert.Equal(2, first.OfType<PlayerLoggedIn>().Count());
    }
}

public class EarningsTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);

    [Fact]
    public void First_reading_is_the_start_and_nothing_is_earned_yet()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(1_000_000, T0);
        Assert.Equal(1_000_000, e.StartBalance);
        Assert.Equal(0, e.Net);
        Assert.Null(e.PerHour);
        Assert.Empty(e.BySource);
    }

    [Fact]
    public void Contract_reward_after_completion_is_attributed_to_contracts()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(1_000, T0);
        e.Apply(new ContractUpdated(T0.AddMinutes(10), ContractChange.Completed, "Deliver", null));
        e.ObserveBalance(26_000, T0.AddMinutes(10).AddSeconds(20));
        Assert.Equal(25_000, e.BySource[ScEarningsSource.Contracts]);
        Assert.Equal(25_000, e.Net);
        Assert.Equal(25_000, e.Earned);
    }

    [Fact]
    public void Hud_and_server_completion_of_one_contract_claim_one_reward()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(0, T0);
        e.Apply(new ContractUpdated(T0.AddMinutes(1), ContractChange.Completed, "A", "id"));
        e.Apply(new MissionEnded(T0.AddMinutes(1).AddSeconds(1), "id", "Complete"));
        e.ObserveBalance(10_000, T0.AddMinutes(1).AddSeconds(5));
        e.ObserveBalance(12_000, T0.AddMinutes(1).AddSeconds(30)); // unrelated, e.g. an insurance refund
        Assert.Equal(10_000, e.BySource[ScEarningsSource.Contracts]);
        Assert.Equal(2_000, e.BySource[ScEarningsSource.Other]);
    }

    [Fact]
    public void Purchases_and_sales_by_sign()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(100_000, T0);
        e.Apply(new ShopResult(T0.AddMinutes(1), "Shop", true, "Buying"));
        e.ObserveBalance(90_000, T0.AddMinutes(1).AddSeconds(1));
        e.Apply(new ShopResult(T0.AddMinutes(2), "Shop", true, "Selling"));
        e.ObserveBalance(150_000, T0.AddMinutes(2).AddSeconds(1));
        Assert.Equal(-10_000, e.BySource[ScEarningsSource.Purchases]);
        Assert.Equal(60_000, e.BySource[ScEarningsSource.Sales]);
        Assert.Equal(10_000, e.Spent);
        Assert.Equal(60_000, e.Earned);
    }

    // Shaped like real LIVE 5.0 lines (ids replaced).
    private const string BuyLine = "<2026-12-15T06:01:00.000Z> [Notice] <CEntityComponentCommodityUIProvider::SendCommodityBuyRequest> Sending SShopCommodityBuyRequest - playerId[1] shopId[2] shopName[SCShop_Admin_lt_base_g] kioskId[3] price[212416.000000] shopPricePerCentiSCU[75.862503] resourceGUID[a] autoLoading[0] quantity[2800.000000 cSCU] Cargo Box Data: boxSize[2.000000] | unitAmount[14] [Team_CoreGameplayFeatures][Shops][UI]";
    private const string SellLine = "<2026-12-15T06:30:00.000Z> [Notice] <CEntityComponentCommodityUIProvider::SendCommoditySellRequest> Sending SShopCommoditySellRequest - playerId[1] shopId[4] shopName[SCShop_Trdpst] kioskId[5] amount[215908.000000] resourceGUID[a] autoLoading[0] quantity[28] transactionMode[ResourceContainer] Cargo Box Data:  [boxSize[2] | unitAmount[14]] [Team_CoreGameplayFeatures][Shops][UI]";

    [Fact]
    public void A_commodity_run_is_netted_under_commodities()
    {
        var p = new GameLogParser();
        var buy = Assert.IsType<CommodityTradeRequested>(Assert.Single(p.Feed(BuyLine)));
        var sell = Assert.IsType<CommodityTradeRequested>(Assert.Single(p.Feed(SellLine)));
        Assert.Equal((false, 212_416m, "SCShop_Admin_lt_base_g"), (buy.Selling, buy.Total, buy.Shop));
        Assert.Equal((true, 215_908m, "SCShop_Trdpst"), (sell.Selling, sell.Total, sell.Shop));

        var e = new ScEarningsTracker();
        e.ObserveBalance(1_000_000, T0);
        e.Apply(buy);
        e.ObserveBalance(787_584, buy.Timestamp.AddSeconds(1));
        e.ObserveBalance(1_003_492, sell.Timestamp.AddSeconds(-1)); // the frame came before the log line
        e.Apply(sell);
        Assert.Equal(3_492, e.BySource[ScEarningsSource.Commodities]);
        Assert.Single(e.BySource);
    }

    [Fact]
    public void A_commodity_request_that_failed_does_not_claim_another_change()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(1_000_000, T0);
        e.Apply(new CommodityTradeRequested(T0.AddMinutes(1), "Shop", false, 200_000));
        e.ObserveBalance(996_500, T0.AddMinutes(1).AddSeconds(20)); // a refuel
        Assert.Equal(-3_500, e.BySource[ScEarningsSource.Other]);
        Assert.False(e.BySource.ContainsKey(ScEarningsSource.Commodities));
    }

    [Fact]
    public void A_sale_that_matches_its_amount_beats_a_later_contract()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(0, T0);
        e.Apply(new CommodityTradeRequested(T0.AddMinutes(1), "Shop", true, 50_000));
        e.Apply(new ContractUpdated(T0.AddMinutes(1).AddSeconds(1), ContractChange.Completed, "A", null));
        e.ObserveBalance(50_000, T0.AddMinutes(1).AddSeconds(2));
        e.ObserveBalance(60_000, T0.AddMinutes(1).AddSeconds(4));
        Assert.Equal(50_000, e.BySource[ScEarningsSource.Commodities]);
        Assert.Equal(10_000, e.BySource[ScEarningsSource.Contracts]);
    }

    [Theory]
    [InlineData(0)] // the sale is read before either change
    [InlineData(1)] // after its own change, which the contract took meanwhile
    [InlineData(2)] // after the contract's change too, which was left under Other meanwhile
    public void A_sale_and_a_contract_total_the_same_whenever_the_sale_is_read(int changesBeforeTheSale)
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(100_000, T0);
        e.Apply(new ContractUpdated(T0.AddSeconds(40), ContractChange.Completed, "A", null));
        var sale = new CommodityTradeRequested(T0.AddSeconds(60), "Shop", true, 50_000);
        if (changesBeforeTheSale == 0) e.Apply(sale);
        e.ObserveBalance(150_000, T0.AddSeconds(61));
        if (changesBeforeTheSale == 1) e.Apply(sale);
        e.ObserveBalance(160_000, T0.AddSeconds(63));
        if (changesBeforeTheSale == 2) e.Apply(sale);
        Assert.Equal(50_000, e.BySource[ScEarningsSource.Commodities]);
        Assert.Equal(10_000, e.BySource[ScEarningsSource.Contracts]);
        Assert.Equal(2, e.BySource.Count);
    }

    [Fact]
    public void A_late_sale_does_not_take_a_payout_of_another_amount()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(0, T0);
        e.Apply(new ContractUpdated(T0.AddSeconds(10), ContractChange.Completed, "A", null));
        e.ObserveBalance(25_000, T0.AddSeconds(12));
        e.Apply(new CommodityTradeRequested(T0.AddSeconds(11), "Shop", true, 50_000));
        e.ObserveBalance(75_000, T0.AddSeconds(14));
        Assert.Equal(25_000, e.BySource[ScEarningsSource.Contracts]);
        Assert.Equal(50_000, e.BySource[ScEarningsSource.Commodities]);
    }

    [Fact]
    public void A_log_line_read_after_the_balance_moved_still_explains_it()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(0, T0);
        e.ObserveBalance(5_000, T0.AddSeconds(30));
        Assert.Equal(5_000, e.BySource[ScEarningsSource.Other]);
        e.Apply(new FundsReceived(T0.AddSeconds(29), "Friend", 5_000));
        Assert.Equal(5_000, e.BySource[ScEarningsSource.PlayerTransfers]);
        Assert.False(e.BySource.ContainsKey(ScEarningsSource.Other));
    }

    [Fact]
    public void Stale_causes_do_not_claim_later_changes()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(0, T0);
        e.Apply(new ShopResult(T0, "Shop", true, "Selling"));
        e.ObserveBalance(1_000, T0.AddMinutes(10));
        Assert.Equal(1_000, e.BySource[ScEarningsSource.Other]);
    }

    [Fact]
    public void Rate_per_hour_after_five_minutes()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(0, T0);
        e.ObserveBalance(50_000, T0.AddMinutes(4));
        Assert.Null(e.PerHour);
        e.ObserveBalance(50_000, T0.AddMinutes(30));
        Assert.Equal(100_000, e.PerHour!.Value, 3);
        Assert.Equal(100_000, e.PerHourOf(ScEarningsSource.Other)!.Value, 3);
        Assert.Equal(0, e.PerHourOf(ScEarningsSource.Contracts)!.Value, 3);
    }

    [Fact]
    public void A_new_log_starts_over()
    {
        var e = new ScEarningsTracker();
        e.ObserveBalance(1, T0);
        e.ObserveBalance(2, T0.AddMinutes(1));
        e.Apply(new LogStarted(T0.AddHours(1)));
        Assert.Null(e.StartBalance);
        Assert.Equal(0, e.Net);
    }
}

public class SessionPartyTests
{
    [Fact]
    public void Party_keeps_join_and_leave_times()
    {
        var s = new StarCitizenSession();
        var t = new DateTimeOffset(2026, 12, 15, 6, 0, 0, TimeSpan.Zero);
        s.Apply(new PartyMemberChanged(t, "Nova", true));
        Assert.Equal(t, s.PartyJoinedAt["Nova"]);
        s.Apply(new PartyMemberChanged(t.AddMinutes(5), "Nova", false));
        Assert.Empty(s.Party);
        Assert.False(s.PartyJoinedAt.ContainsKey("Nova"));
        Assert.Equal(t.AddMinutes(5), s.PartyLeftAt["Nova"]);
        s.Apply(new PartyMemberChanged(t.AddMinutes(6), "Nova", true));
        Assert.Empty(s.PartyLeftAt);
    }
}

public class CommodityTradeLineTests
{
    private const string Head = "<2026-12-27T07:13:22.000Z> [Notice] <CEntityComponentCommodityUIProvider::SendCommodity";
    private static readonly Guid Rmc = new("a0e6c4cf-face-4f52-a020-dfa869607901");

    private static CommodityTradeRequested Trade(string line) => Assert.Single(new GameLogParser().Feed(line).OfType<CommodityTradeRequested>());

    [Theory]
    [InlineData("SellRequest> Sending SShopCommoditySellRequest - playerId[1] shopId[2] shopName[SCShop_X] kioskId[3] amount[215908.000000] resourceGUID[a0e6c4cf-face-4f52-a020-dfa869607901] autoLoading[0] quantity[28] transactionMode[ResourceContainer] Cargo Box Data:  [boxSize[2] | unitAmount[14]] [Team_X]", true)]
    [InlineData("BuyRequest> Sending SShopCommodityBuyRequest - playerId[1] shopId[2] shopName[SCShop_X] kioskId[3] price[215908.000000] shopPricePerCentiSCU[77.11] resourceGUID[a0e6c4cf-face-4f52-a020-dfa869607901] autoLoading[0] quantity[2800.000000 cSCU] Cargo Box Data: boxSize[2.000000] | unitAmount[14] [Team_X]", false)]
    public void Both_directions_give_the_commodity_and_whole_scu(string line, bool selling)
    {
        var t = Trade(Head + line);
        Assert.Equal((selling, 215908m, (Guid?)Rmc, (decimal?)28m, true), (t.Selling, t.Total, t.ResourceGuid, t.Scu, t.ScuMatchesBoxes));
    }

    [Theory]
    [InlineData("quantity[28] Cargo Box Data:  [boxSize[2] | unitAmount[13]]")]
    [InlineData("quantity[28] Cargo Box Data:  [boxSize[8] | unitAmount[3]] [boxSize[4] | unitAmount[1]]")]
    [InlineData("quantity[28]")]
    public void Boxes_that_do_not_plainly_add_up_are_flagged(string rest)
    {
        var t = Trade(Head + "SellRequest> shopName[S] amount[100.000000] resourceGUID[x] " + rest);
        Assert.Equal((28m, false, null), (t.Scu, t.ScuMatchesBoxes, t.ResourceGuid));
    }

    [Fact]
    public void A_trade_is_confirmed_once_and_only_by_its_own_amount()
    {
        var t0 = new DateTimeOffset(2026, 12, 27, 7, 0, 0, TimeSpan.Zero);
        var e = new ScEarningsTracker();
        var confirmed = new List<CommodityTradeRequested>();
        e.CommodityTradeConfirmed += confirmed.Add;
        var trade = new CommodityTradeRequested(t0, "S", true, 50_000);
        e.ObserveBalance(100_000, t0);
        e.Apply(trade);
        e.ObserveBalance(120_000, t0.AddSeconds(2));
        Assert.Empty(confirmed);
        e.ObserveBalance(170_000, t0.AddSeconds(4));
        Assert.Same(trade, Assert.Single(confirmed));

        // The telemetry frame can arrive before the log line.
        e.ObserveBalance(140_000, t0.AddMinutes(5));
        e.Apply(new CommodityTradeRequested(t0.AddMinutes(5), "S", false, 30_000));
        Assert.Equal(2, confirmed.Count);
    }
}
