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
}
