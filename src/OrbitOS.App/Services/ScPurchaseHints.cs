using System.Globalization;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.Services;

/// <summary>
/// Where the player last bought each material, since some may still be there. Game.log only says that a trade was asked
/// for, so a purchase counts once the balance confirms it; one that is not confirmed is shown as just that.
/// </summary>
internal sealed class ScPurchaseHints
{
    private readonly Dictionary<Guid, (decimal Scu, string Place)> _bought = [];
    private readonly List<(CommodityTradeRequested Trade, string? Place)> _asked = [];
    private DateTimeOffset? _log;

    /// <summary>A trade the player asked for.</summary>
    /// <param name="trade">The trade from Game.log.</param>
    /// <param name="place">Where the player was then, or null when that is not known.</param>
    public void Ask(CommodityTradeRequested trade, string? place)
    {
        if (trade.ResourceGuid is null) return;
        // After a sale nobody knows whether an older unconfirmed purchase is still around.
        if (trade.Selling) _asked.RemoveAll(a => a.Trade.ResourceGuid == trade.ResourceGuid && !a.Trade.Selling);
        _asked.Add((trade, place));
    }

    /// <summary>The balance changed by this trade's total, so it went through.</summary>
    public void Confirm(CommodityTradeRequested trade)
    {
        var i = _asked.FindIndex(a => ReferenceEquals(a.Trade, trade));
        var place = i >= 0 ? _asked[i].Place : null;
        if (i >= 0) _asked.RemoveAt(i);
        if (trade.ResourceGuid is not { } id) return;
        if (trade is { Selling: false, Scu: { } scu and > 0 } && place is not null)
            _bought[id] = (_bought.TryGetValue(id, out var b) && b.Place == place ? b.Scu + scu : scu, place);
        else _bought.Remove(id);   // the rest may be anywhere
    }

    /// <summary>The game started a log, or the same log is read again from its beginning.</summary>
    public void LogStarted(DateTimeOffset at)
    {
        // Reading it again repeats what was asked for, but not what the balance confirmed.
        _asked.Clear();
        if (_log != at) _bought.Clear();
        _log = at;
    }

    /// <summary>Forgets everything (developer mode was switched).</summary>
    public void Clear()
    {
        _asked.Clear();
        _bought.Clear();
        _log = null;
    }

    /// <summary>What to say about this material, or null.</summary>
    public string? About(Guid material)
    {
        if (_bought.TryGetValue(material, out var b)) return $"You last bought {Amount(b.Scu)} SCU at {b.Place}, so some may be there or in your ship";
        return _asked.LastOrDefault(a => a.Trade.ResourceGuid == material) is { Trade: { Selling: false, Scu: { } scu and > 0 }, Place: { } place }
            ? $"You last asked to buy {Amount(scu)} SCU at {place}. The log doesn't say whether it went through" : null;
    }

    private static string Amount(decimal scu) => scu.ToString("#,0.##", CultureInfo.InvariantCulture);
}
