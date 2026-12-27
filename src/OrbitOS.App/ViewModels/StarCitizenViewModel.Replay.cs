using Nexus.Core.Telemetry;
using OrbitOS.App.Services.Replay;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

/// <summary>
/// Saves the instant replay when the player is downed or killed (<see cref="OrbitOSSettings.SaveReplayOnDeath"/>),
/// destroys another player's ship (<see cref="OrbitOSSettings.SaveReplayOnShipKill"/>) or gets a higher CrimeStat
/// (<see cref="OrbitOSSettings.SaveReplayOnCrimeStat"/>). Telemetry reports every death; Game.log only some, so it is
/// the fallback for a game without telemetry. Only Game.log reports kills.
/// </summary>
/// <remarks>This presses the recorder's shortcut. It never sends a game action (Developer Terms §4).</remarks>
public sealed partial class StarCitizenViewModel
{
    /// <summary>Older events are the backlog read when OrbitOS starts, not something that just happened.</summary>
    private static readonly TimeSpan JustNow = TimeSpan.FromSeconds(10);

    /// <summary>The start of the game's own notice, in an English game.</summary>
    private const string IncapacitatedNotice = "Incapacitated:";

    /// <summary>Saves one replay; true when a clip was written. Null: this app has no instant replay to save.</summary>
    internal Func<Task<bool>>? SaveReplay { get; set; }

    /// <summary>The replay saved last, for tests to wait on.</summary>
    internal Task LastReplay { get; private set; } = Task.CompletedTask;

    private readonly DeathReplayTrigger _replayTrigger = new();
    private readonly HashSet<string> _shipsKilled = new(StringComparer.Ordinal);
    private DateTimeOffset? _lastReplayAt;

    /// <summary>
    /// A CrimeStat this soon after a saved replay is that event again: telemetry and Game.log both report it, and it
    /// follows the kill that caused it.
    /// </summary>
    private static readonly TimeSpan CrimeStatFollows = TimeSpan.FromSeconds(10);

    /// <summary>On entering a jurisdiction (also by respawning in it) the game announces the CrimeStat already held there.</summary>
    private static readonly TimeSpan JurisdictionAnnounces = TimeSpan.FromSeconds(10);

    private DateTimeOffset? _enteredJurisdictionAt;
    private (string Jurisdiction, uint Rating, DateTimeOffset At)? _lastRating;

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
            case LogStarted:
                _shipsKilled.Clear();
                _enteredJurisdictionAt = null;
                break;
            case JurisdictionEntered:
                _enteredJurisdictionAt = e.Timestamp;
                break;
            case CrimeStatChanged { Direction: > 0 } when !(e.Timestamp - _enteredJurisdictionAt < JurisdictionAnnounces):
                ReplayOnCrimeStat(e.Timestamp);
                break;
            case VehicleDestroyed v when IsShipKill(v):
                ReplayIf(e.Timestamp, _settings().SaveReplayOnShipKill, _ => _shipsKilled.Add(v.VehicleId));
                break;
        }
    }

    /// <summary>
    /// The rating is per jurisdiction, so only a rise between two readings in the same one is a new crime. Frames that
    /// do not say where the player is (loading, respawning) are skipped.
    /// </summary>
    private void ReplayOnRating(ScTelemetrySnapshot snap)
    {
        if (snap.Actor is not { Location.Jurisdiction.Id: { Length: > 0 } jurisdiction } a) return;
        var last = _lastRating;
        _lastRating = (jurisdiction, a.CrimeStat, snap.ReceivedAt);
        if (last is { } l && l.Jurisdiction == jurisdiction && a.CrimeStat > l.Rating && snap.ReceivedAt - l.At < JustNow)
            ReplayOnCrimeStat(snap.ReceivedAt);
    }

    private void ReplayOnCrimeStat(DateTimeOffset at) =>
        ReplayIf(at, _settings().SaveReplayOnCrimeStat, now => !(now - _lastReplayAt < CrimeStatFollows));

    /// <summary>The player destroyed a vehicle another player owns. Whether anyone was aboard is not in the log.</summary>
    private bool IsShipKill(VehicleDestroyed v) =>
        v.OwnerId is not null && v.OwnerId != v.KillerId
        && _session.Handle is { } me && string.Equals(v.Killer, me, StringComparison.OrdinalIgnoreCase);

    /// <summary>A downed player who has most of their health back was revived; the game sends no event for it.</summary>
    private void ReplayOnHealth(ScTelemetrySnapshot snap)
    {
        if (snap.Actor?.Health?.Fraction is > 0.5) _replayTrigger.Healthy(Clock());
    }

    private void ReplayIf(DateTimeOffset at, Func<DateTimeOffset, bool> trigger) =>
        ReplayIf(at, _settings().SaveReplayOnDeath, trigger);

    private void ReplayIf(DateTimeOffset at, bool wanted, Func<DateTimeOffset, bool> trigger)
    {
        var now = Clock();
        if (_runningDev || SaveReplay is not { } save || !wanted || (now - at).Duration() > JustNow) return;
        if (!trigger(now)) return;
        // The replay about to be saved for the last event will include this one.
        if (_lastReplayAt is { } last && now - last < ReplaySaver.Aftermath) return;
        LastReplay = SaveReplayAsync(save, now);
        LastReplay.Forget(ReplaySaver.Area);
    }

    /// <summary>Events close to a save share its clip, unless no clip came of it.</summary>
    private async Task SaveReplayAsync(Func<Task<bool>> save, DateTimeOffset now)
    {
        _lastReplayAt = now;
        var saved = false;
        try { saved = await save(); }
        finally
        {
            if (!saved && _lastReplayAt == now) _lastReplayAt = null; // unless a newer save has started
        }
    }
}
