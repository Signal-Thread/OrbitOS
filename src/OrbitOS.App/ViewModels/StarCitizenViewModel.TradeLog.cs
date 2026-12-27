using CommunityToolkit.Mvvm.ComponentModel;
using SignalThread.Orbit.GameLog;

namespace OrbitOS.App.ViewModels;

// Feeds the Trade log card (ScTradeLogViewModel): trades from Game.log, and the balance changes that confirm them.
public sealed partial class StarCitizenViewModel
{
    private DateTimeOffset _startedAt = DateTimeOffset.MinValue;

    /// <summary>The Trade log card's trades.</summary>
    public ScTradeLogViewModel TradeLog { get; internal set; }

    /// <summary>Whether the Trade log card shows: the setting is on, or this is sample data.</summary>
    [ObservableProperty] private bool _hasTradeLog;

    private void NewEarnings()
    {
        _earnings = new ScEarningsTracker();
        _earnings.CommodityTradeConfirmed += t => TradeLog.Confirm(t);
    }

    /// <summary>
    /// A trade made while OrbitOS runs. The log is read from its beginning at every start, and an older trade in it may
    /// have been sent before, so those are left out.
    /// </summary>
    private void NoteTrade(GameLogEvent e)
    {
        if (e is CommodityTradeRequested trade && !_runningDev && trade.Timestamp >= _startedAt)
            TradeLog.Add(trade, _tradeLocation, _tradeLocationIsLive);
    }

    private void ShowTradeLog()
    {
        HasTradeLog = _runningDev || _settings().UexTradeLog.Enabled;
        TradeLog.Refresh();
    }
}

/// <summary>Commodity trades on their way to the player's UEX trade log; only while that is on.</summary>
public sealed class ScTradeLogCard(StarCitizenViewModel sc)
    : ScCardViewModel(sc, "sc.tradelog", Resources.StarCitizenStrings.CardTradeLog, s => [s.TradeLog.Status], applies: s => s.HasTradeLog);
