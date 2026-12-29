using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

// The official 5.0 telemetry on the location, contract and pilot cards (#376-#378): it runs after the Game.log
// values are shown, so whatever the telemetry knows replaces the log's version and the log stays the fallback.
public sealed partial class StarCitizenViewModel
{
    /// <summary>Per refresh (UI thread), after <see cref="ShowSession"/>: the telemetry's view of the journey cards.</summary>
    private void ShowJourney(ScTelemetrySnapshot? snap)
    {
        var live = TelemetryLive && snap is { Frames: > 0 };
        // A stale stream keeps showing its last values (the status bar says it is stale); only the earnings clock needs fresh frames.
        var stale = !live && snap is { Frames: > 0, IsStale: true } && _feeds.IsConnected;
        var current = live || stale ? snap : null;
        var now = Clock();
        ShowActivityEarnings(snap, live);
        ShowLocation(current, now);
        ShowPilot(current);
        ShowContract(current, now);
    }

    private void ResetJourney()
    {
        ResetActivity();
        ResetLocation();
        ResetPilot();
        ResetContract();
        TradeRoutes.Reset();
        TradeLog.Clear();
        _purchases.Clear();
        _places.Clear();
    }

    /// <summary>Tests: show one snapshot as if it had just arrived on a live telemetry stream.</summary>
    internal void ShowLiveSnapshot(ScTelemetrySnapshot snap)
    {
        TelemetryLive = true;
        NotePlace(ScTelemetryStatus.Connected, snap);
        ShowTelemetry(snap, live: true);
        ShowSession();
        ShowCombatAndCommunity(snap);
        ShowJourney(snap);
        ShowShipStatus(snap);
        ShowLoadout(snap);
    }

    /// <summary>Tests: one Game.log event, as the log tail would deliver it.</summary>
    internal void ApplyLogEvent(GameLogEvent e) => ApplyLog(e);
}
