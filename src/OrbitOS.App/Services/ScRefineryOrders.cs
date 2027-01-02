using System.Collections.ObjectModel;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.Services;

/// <summary>
/// Finished refinery orders that wait to be collected, from Game.log's notifications. The log doesn't say that an order
/// was collected, but the game announces the ones still waiting again at every login. So each login starts the list
/// over, and until then the player takes an order off by hand. UI thread only.
/// </summary>
internal sealed class ScRefineryOrders
{
    private const int Limit = 5;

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
        if (e is LogStarted or JoinedShard) Waiting.Clear();
        if (e is not HudNotification n || !n.Text.Contains("refinery", StringComparison.OrdinalIgnoreCase)
            || !n.Text.Contains("complete", StringComparison.OrdinalIgnoreCase)) return;
        var order = new RefineryOrder(n.Timestamp, n.Text.Replace('\n', ' '));
        if (collected.Contains(order)) return;
        Waiting.Insert(0, order);
        if (Waiting.Count > Limit) Waiting.RemoveAt(Limit);
    }
}
