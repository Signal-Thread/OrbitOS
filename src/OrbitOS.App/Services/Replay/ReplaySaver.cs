using System.Diagnostics;
using Nexus.Core.Telemetry;
using OrbitOS.App.Resources;

namespace OrbitOS.App.Services.Replay;

/// <summary>
/// Keeps an instant replay on while the player wants one, and saves it: waits a moment so the clip includes the end,
/// presses the recorder's shortcut, then checks that a clip was written and tells the player what to do when none was.
/// </summary>
public sealed class ReplaySaver(InstantReplay replay, TimeProvider? clock = null)
{
    /// <summary>The prompt's key, and the area failures are logged under.</summary>
    internal const string Area = "Replay: save after a death";

    /// <summary>How long play goes on before the replay is saved, so it does not cut off at the killing shot.</summary>
    internal static readonly TimeSpan Aftermath = TimeSpan.FromSeconds(3);

    /// <summary>How long to wait for other keys to be let go. Longer would push the start out of the replay.</summary>
    internal static readonly TimeSpan KeysPatience = TimeSpan.FromSeconds(8);

    /// <summary>How long the recorder gets to write the clip.</summary>
    internal static readonly TimeSpan WritePatience = TimeSpan.FromSeconds(60);

    /// <summary>How long NVIDIA gets to say its replay is on.</summary>
    internal static readonly TimeSpan TurnOnPatience = TimeSpan.FromSeconds(8);

    private static readonly TimeSpan KeysPoll = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan TurnOnPoll = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan WritePoll = TimeSpan.FromSeconds(2);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);

    /// <summary>The game run it was last looked after for, so a player who then turns it off is left alone.</summary>
    private int? _handledGame;

    /// <summary>The Game Bar's was looked after once, before any game was in front.</summary>
    private bool _readied;

    /// <summary>Whether this PC has an instant replay to save.</summary>
    public bool IsSupported => replay.IsSupported;

    /// <summary>One line on which replay is on, for Settings.</summary>
    public string Status => !replay.IsSupported ? StarCitizenStrings.ReplayStatusUnsupported
        : replay.Active is { } on ? string.Format(StarCitizenStrings.ReplayStatusOn, on.Name)
        : string.Format(StarCitizenStrings.ReplayStatusOff, replay.NvidiaToTurnOn is { } nvidia ? nvidia.Name : replay.GameBar!.Name);

    /// <summary>
    /// Turns an instant replay on when none is: once each time the game is run. NVIDIA's takes a key press, so only while
    /// the game is in front; without it, the Game Bar's is turned on ahead of the game too. True when one is on afterwards.
    /// </summary>
    public async Task<bool> EnsureOnAsync()
    {
        if (!replay.IsSupported || !await _oneAtATime.WaitAsync(0).ConfigureAwait(false)) return false;
        try
        {
            if (replay.GameInFront() is not { } game)
            {
                // The Game Bar's is a setting, best changed before the game starts.
                if (!_readied && replay.Active is null && replay.NvidiaToTurnOn is null) replay.GameBar!.TurnOn();
                _readied = true;
                return replay.Active is not null;
            }
            if (game == _handledGame) return replay.Active is not null;
            if (replay.Active is null && replay.NvidiaToTurnOn is { } nvidia)
            {
                var request = replay.Press(nvidia.ToggleKeys);
                if (request is ReplayRequest.KeysHeld or ReplayRequest.GameNotInFront) return false; // next time
                _handledGame = game; // pressed: a second press could turn it off again
                var pressedAt = _clock.GetUtcNow();
                while (request == ReplayRequest.Sent && !nvidia.IsOn && _clock.GetUtcNow() - pressedAt < TurnOnPatience)
                    await Task.Delay(TurnOnPoll, _clock).ConfigureAwait(false);
                Trace.TraceInformation($"Replay: NVIDIA's turned on: {nvidia.IsOn}.");
            }
            _handledGame = game;
            if (replay.Active is not null) return true;
            replay.GameBar!.TurnOn();
            Trace.TraceInformation($"Replay: the Xbox Game Bar's turned on: {replay.GameBar.IsOn}.");
            return replay.GameBar.IsOn;
        }
        finally
        {
            _oneAtATime.Release();
        }
    }

    /// <summary>Saves the replay. True when a clip was written.</summary>
    public async Task<bool> SaveAsync()
    {
        if (!replay.IsSupported) return false;
        await Task.Delay(Aftermath, _clock).ConfigureAwait(false);

        if (replay.Active is not { } recorder)
        {
            Failures.Prompt(Area, StarCitizenStrings.ReplayNoneOn);
            return false;
        }
        var askedAt = _clock.GetUtcNow();
        var request = replay.Press(recorder.SaveKeys);
        while (request == ReplayRequest.KeysHeld && _clock.GetUtcNow() - askedAt < KeysPatience)
        {
            await Task.Delay(KeysPoll, _clock).ConfigureAwait(false);
            request = replay.Press(recorder.SaveKeys);
        }
        switch (request)
        {
            case ReplayRequest.GameNotInFront:
                Trace.TraceInformation("Replay: not saved, Star Citizen was not in front.");
                return false;
            case ReplayRequest.KeysHeld:
                Trace.TraceInformation("Replay: not saved, another key was held the whole time.");
                return false;
        }

        // A blocked key press is not always reported (a game run as administrator), so only the clip counts.
        if (request == ReplayRequest.Sent)
        {
            var sentAt = _clock.GetUtcNow();
            while (_clock.GetUtcNow() - sentAt < WritePatience)
            {
                await Task.Delay(WritePoll, _clock).ConfigureAwait(false);
                if (!recorder.HasClipSince(askedAt)) continue;
                Trace.TraceInformation($"Replay: saved by {recorder.Name}.");
                UserPrompts.Clear(Area);
                return true;
            }
        }
        Failures.Prompt(Area, recorder.NotSaved);
        return false;
    }
}
