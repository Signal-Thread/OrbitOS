using System.Diagnostics;
using Nexus.Core.Telemetry;
using OrbitOS.App.Resources;

namespace OrbitOS.App.Services.Replay;

/// <summary>
/// Saves the instant replay that is on: waits a moment so the clip includes the end,
/// presses the recorder's shortcut, then checks that a clip was written and tells the player what to do when none was.
/// </summary>
public sealed class ReplaySaver(InstantReplay replay, TimeProvider? clock = null)
{
    /// <summary>The prompt's key, and the area failures are logged under.</summary>
    internal const string Area = "Replay: save";

    /// <summary>How long play goes on before the replay is saved, so it does not cut off at the killing shot.</summary>
    internal static readonly TimeSpan Aftermath = TimeSpan.FromSeconds(3);

    /// <summary>
    /// How long to wait for other keys to be let go: a pilot who just won a fight can still be holding boost (Shift).
    /// Longer would push the start out of the Game Bar's usual 30-second replay.
    /// </summary>
    internal static readonly TimeSpan KeysPatience = TimeSpan.FromSeconds(15);

    /// <summary>How long the recorder gets to write the clip.</summary>
    internal static readonly TimeSpan WritePatience = TimeSpan.FromSeconds(60);

    /// <summary>How long NVIDIA gets to say its replay is on.</summary>
    internal static readonly TimeSpan TurnOnPatience = TimeSpan.FromSeconds(8);

    private static readonly TimeSpan KeysPoll = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan TurnOnPoll = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan WritePoll = TimeSpan.FromSeconds(2);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>Whether this PC has an instant replay to save.</summary>
    public bool IsSupported => replay.IsSupported;

    /// <summary>One line on which replay is on, for Settings.</summary>
    public string Status => !replay.IsSupported ? StarCitizenStrings.ReplayStatusUnsupported
        : replay.Active is { } on ? string.Format(StarCitizenStrings.ReplayStatusOn, on.Name)
        : StarCitizenStrings.ReplayStatusOff;

    /// <summary>None is on, and NVIDIA's can be turned on.</summary>
    public bool CanTurnOnNvidia => replay.Active is null && replay.NvidiaToTurnOn is not null;

    /// <summary>None is on, and the Xbox Game Bar's can be turned on.</summary>
    public bool CanTurnOnGameBar => replay.IsSupported && replay.Active is null;

    /// <summary>
    /// Turns NVIDIA's on with its shortcut. Only for a button the player clicks. True when it says it is on.
    /// </summary>
    public async Task<bool> TurnOnNvidiaAsync()
    {
        // Read again: the shortcut is a toggle, and it may have been turned on since the button was shown.
        if (replay.NvidiaToTurnOn is not { } nvidia) return replay.Active is not null;
        var request = replay.Press(nvidia.ToggleKeys, onlyInGame: false);
        var pressedAt = _clock.GetUtcNow();
        while (request == ReplayRequest.Sent && !nvidia.IsOn && _clock.GetUtcNow() - pressedAt < TurnOnPatience)
            await Task.Delay(TurnOnPoll, _clock).ConfigureAwait(false);
        return nvidia.IsOn;
    }

    /// <summary>Turns the Xbox Game Bar's on in the Windows settings. Only for a button the player clicks.</summary>
    public bool TurnOnGameBar()
    {
        replay.GameBar?.TurnOn();
        return replay.GameBar is { IsOn: true };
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
