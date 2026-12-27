using Nexus.Core.Telemetry;
using OrbitOS.App.Services.Replay;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

/// <summary>
/// Saves the Windows instant replay when the player is downed or killed, while
/// <see cref="OrbitOSSettings.SaveReplayOnDeath"/> is on. Telemetry reports every death; Game.log only some, so it is
/// the fallback for a game without telemetry.
/// </summary>
/// <remarks>This presses a Windows shortcut. It never sends a game action (Developer Terms §4).</remarks>
public sealed partial class StarCitizenViewModel
{
    /// <summary>Older events are the backlog read when OrbitOS starts, not something that just happened.</summary>
    private static readonly TimeSpan JustNow = TimeSpan.FromSeconds(10);

    /// <summary>The start of the game's own notice, in an English game.</summary>
    private const string IncapacitatedNotice = "Incapacitated:";

    /// <summary>Saves one replay. Null: this app has no instant replay to save.</summary>
    internal Func<Task>? SaveReplay { get; set; }

    private readonly DeathReplayTrigger _replayTrigger = new();

    private void ReplayOnTelemetry(ScTelemetryEvent e)
    {
        switch (e.Kind)
        {
            case ScTelemetryEventKind.Downed: ReplayIf(e.At, _replayTrigger.Downed); break;
            case ScTelemetryEventKind.Died: ReplayIf(e.At, _replayTrigger.Died); break;
            case ScTelemetryEventKind.Spawned or ScTelemetryEventKind.Respawned: _replayTrigger.Respawned(); break;
        }
    }

    private void ReplayOnLog(GameLogEvent e)
    {
        switch (e)
        {
            case PlayerDied d when _session.Handle is null || string.Equals(d.Actor, _session.Handle, StringComparison.OrdinalIgnoreCase):
                ReplayIf(e.Timestamp, _replayTrigger.Died);
                break;
            case HudNotification n when n.Text.StartsWith(IncapacitatedNotice, StringComparison.Ordinal):
                ReplayIf(e.Timestamp, _replayTrigger.Downed);
                break;
        }
    }

    /// <summary>A downed player who has most of their health back was revived; the game sends no event for it.</summary>
    private void ReplayOnHealth(ScTelemetrySnapshot snap)
    {
        if (snap.Actor?.Health?.Fraction is > 0.5) _replayTrigger.Healthy(Clock());
    }

    private void ReplayIf(DateTimeOffset at, Func<DateTimeOffset, bool> trigger)
    {
        var now = Clock();
        if (_runningDev || SaveReplay is not { } save || !_settings().SaveReplayOnDeath || (now - at).Duration() > JustNow) return;
        if (trigger(now)) save().Forget(ReplaySaver.Area);
    }
}
