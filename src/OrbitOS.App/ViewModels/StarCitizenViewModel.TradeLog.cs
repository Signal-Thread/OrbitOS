using CommunityToolkit.Mvvm.ComponentModel;
using OrbitOS.App.Services;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

// Feeds the Trade log card (ScTradeLogViewModel): trades from Game.log, and the balance changes that confirm them.
public sealed partial class StarCitizenViewModel
{
    private readonly ScPlaceHistory _places = new();
    private DateTimeOffset _startedAt = DateTimeOffset.MinValue;

    /// <summary>The Trade log card's trades.</summary>
    public ScTradeLogViewModel TradeLog { get; internal set; }

    /// <summary>Whether the Trade log card shows: the setting is on, or this is sample data.</summary>
    [ObservableProperty] private bool _hasTradeLog;

    private void NewEarnings()
    {
        _earnings = new ScEarningsTracker();
        _earnings.CommodityTradeConfirmed += t =>
        {
            TradeLog.Confirm(t);
            _purchases.Confirm(t);
            Crafting?.Refresh();   // null while the cards are being made
        };
    }

    /// <summary>
    /// A trade made while OrbitOS runs. The log is read from its beginning at every start, and an older trade in it may
    /// have been sent before, so those are left out. So are trades on a test server: its money and prices are not the
    /// real ones.
    /// </summary>
    private void NoteTrade(GameLogEvent e)
    {
        if (e is CommodityTradeRequested trade && !OnSample && trade.Timestamp >= _startedAt && !OnTestServer)
        {
            var place = _places.At(trade.Timestamp);
            TradeLog.Add(trade, place ?? _tradeLocation, placeIsLive: place is not null);
        }
    }

    /// <summary>
    /// Before the log is read, on every tick: where live telemetry puts the player. Its last frame stays after telemetry
    /// drops, and until the first one after it is back, so only a new frame counts.
    /// </summary>
    internal void NotePlace(ScTelemetryStatus status, ScTelemetrySnapshot snap)
    {
        if (status != ScTelemetryStatus.Connected || snap.IsStale || snap.Game?.IsLoadingOrMenu == true) _places.Interrupt();
        else if (snap.ReceivedAt != _lastFrameBeforeDrop) _places.Observe(PlaceIn(snap) ?? [], snap.ReceivedAt);
    }

    private void ShowTradeLog()
    {
        HasTradeLog = OnSample || _settings().UexTradeLog.Enabled;
        TradeLog.Refresh();
    }
}

/// <summary>Commodity trades on their way to the player's UEX trade log; only while that is on.</summary>
public sealed class ScTradeLogCard(StarCitizenViewModel sc)
    : ScCardViewModel(sc, "sc.tradelog", Resources.StarCitizenStrings.CardTradeLog, s => [s.TradeLog.Status], applies: s => s.HasTradeLog);
