using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.Tests;

/// <summary>Which finished refinery orders still wait to be collected.</summary>
public sealed class ScRefineryOrdersTests
{
    private const string Levski = "A Refinery Work Order has been Completed at Levski";
    private const string TwoAtHurL1 = "2 Refinery Work Orders have been Completed at HUR-L1";
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);

    private readonly ScRefineryOrders _orders = new();

    private static HudNotification Notice(int minute, string text = Levski) => new(T0.AddMinutes(minute), text, null);

    private void Play(IReadOnlyCollection<RefineryOrder> collected, params GameLogEvent[] events)
    {
        foreach (var e in events) _orders.Apply(e, collected);
    }

    private IEnumerable<string> Texts => _orders.Waiting.Select(o => o.Text);

    [Fact]
    public void Orders_that_finish_while_playing_are_all_listed_newest_first()
    {
        Play([], new JoinedShard(T0, "a"), Notice(1), Notice(90, TwoAtHurL1));
        Assert.Equal([TwoAtHurL1, Levski], Texts);
    }

    /// <summary>The game announces an order again at every login until it is collected, and does not log the collecting.</summary>
    [Fact]
    public void An_order_still_waiting_at_the_next_login_is_listed_once()
    {
        Play([], new JoinedShard(T0, "a"), Notice(1), new JoinedShard(T0.AddMinutes(30), "b"), Notice(31));
        Assert.Equal([new RefineryOrder(T0.AddMinutes(31), Levski)], _orders.Waiting);
    }

    [Fact]
    public void An_order_the_game_no_longer_announces_at_login_is_gone()
    {
        Play([], new JoinedShard(T0, "a"), Notice(1), Notice(1, TwoAtHurL1), new JoinedShard(T0.AddMinutes(30), "b"), Notice(31, TwoAtHurL1));
        Assert.Equal([TwoAtHurL1], Texts);
    }

    [Fact]
    public void Another_log_or_the_same_one_read_again_starts_empty()
    {
        Play([], new LogStarted(T0), Notice(1), new LogStarted(T0));
        Assert.Empty(_orders.Waiting);
    }

    [Fact]
    public void A_collected_order_stays_away_when_the_log_is_read_again()
    {
        Play([new RefineryOrder(T0.AddMinutes(1), Levski)], new LogStarted(T0), Notice(1), Notice(1, TwoAtHurL1), Notice(60));
        Assert.Equal([new RefineryOrder(T0.AddMinutes(60), Levski), new RefineryOrder(T0.AddMinutes(1), TwoAtHurL1)], _orders.Waiting);
    }
}
