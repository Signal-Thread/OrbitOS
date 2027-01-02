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
    public void An_order_announced_again_after_joining_is_listed_once()
    {
        Play([], new JoinedShard(T0, "a"), Notice(1), new JoinedShard(T0.AddMinutes(30), "b"), Notice(31));
        Assert.Equal([new RefineryOrder(T0.AddMinutes(31), Levski)], _orders.Waiting);
    }

    [Fact]
    public void A_new_count_for_a_station_takes_the_place_of_the_old_one()
    {
        Play([], Notice(1), new JoinedShard(T0.AddMinutes(30), "b"), Notice(31, "2 Refinery Work Orders have been Completed at Levski"));
        Assert.Equal(["2 Refinery Work Orders have been Completed at Levski"], Texts);
    }

    [Fact]
    public void Changing_shards_without_an_announcement_keeps_what_waits()
    {
        Play([], new JoinedShard(T0, "a"), Notice(1), Notice(2, TwoAtHurL1), new JoinedShard(T0.AddMinutes(30), "b"));
        Assert.Equal([TwoAtHurL1, Levski], Texts);
    }

    [Fact]
    public void An_order_that_finishes_long_after_joining_is_another_one()
    {
        Play([], Notice(1), new JoinedShard(T0.AddMinutes(30), "b"), Notice(90));
        Assert.Equal([Levski, Levski], Texts);
    }

    [Fact]
    public void Every_order_is_listed_however_many_wait()
    {
        Play([], [.. Enumerable.Range(1, 6).Select(i => Notice(i, $"A Refinery Work Order has been Completed at Station {i}"))]);
        Assert.Equal(6, _orders.Waiting.Count);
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
