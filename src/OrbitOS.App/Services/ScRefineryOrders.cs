using System.Collections.ObjectModel;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.Services;

/// <summary>
/// Finished refinery orders that wait to be collected, from Game.log's notifications. The log doesn't say that an order
/// was collected, but the game announces the ones still waiting again at every login. So a new log starts the list over.
/// Joining a shard doesn't: it may come without announcements, and then the orders still wait. UI thread only.
/// </summary>
internal sealed class ScRefineryOrders
{
    /// <summary>How long after joining a shard an announcement is taken to be a repeated one. Seen after 34 s to 8 min.</summary>
    private static readonly TimeSpan Repeating = TimeSpan.FromMinutes(10);

    private DateTimeOffset? _joinedAt;

    /// <summary>The orders, newest first.</summary>
    public ObservableCollection<RefineryOrder> Waiting { get; } = [];

    /// <summary>
    /// Any notification that names a refinery and says "complete" counts, shown as the game wrote it: "A Refinery Work
    /// Order has been Completed at Levski", or "2 Refinery Work Orders have been Completed at Levski".
    /// </summary>
    /// <param name="e">The event from Game.log.</param>
    /// <param name="collected">Orders the player already took off the list; the log may be read again.</param>
    public void Apply(GameLogEvent e, IReadOnlyCollection<RefineryOrder> collected)
    {
        switch (e)
        {
            case LogStarted:
                Waiting.Clear();
                _joinedAt = null;
                break;
            case JoinedShard:
                _joinedAt = e.Timestamp;
                break;
            case HudNotification n when n.Text.Contains("refinery", StringComparison.OrdinalIgnoreCase)
                                        && n.Text.Contains("complete", StringComparison.OrdinalIgnoreCase):
                var order = new RefineryOrder(n.Timestamp, n.Text.Replace('\n', ' '));
                DropRepeated(order);
                if (!collected.Contains(order)) Waiting.Insert(0, order);
                break;
        }
    }

    /// <summary>Announced again after joining: it takes the place of what the same station had waiting before.</summary>
    private void DropRepeated(RefineryOrder order)
    {
        if (_joinedAt is not { } joined || order.At - joined > Repeating) return;
        foreach (var old in Waiting.Where(o => o.At < joined && Station(o) == Station(order)).ToList()) Waiting.Remove(old);
    }

    private static string Station(RefineryOrder order) => order.Text[(order.Text.LastIndexOf(" at ", StringComparison.Ordinal) + 1)..];
}
