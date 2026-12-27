using System.Diagnostics;
using Nexus.Core.Telemetry;

namespace OrbitOS.App.Services.Replay;

/// <summary>
/// Saves one instant replay: waits a moment so the clip includes the end, asks for it, then checks that a clip was
/// written and tells the player what to turn on when none was.
/// </summary>
public sealed class ReplaySaver(IInstantReplay replay, TimeProvider? clock = null)
{
    /// <summary>The prompt's key, and the area failures are logged under.</summary>
    internal const string Area = "Replay: save after a death";

    /// <summary>How long play goes on before the replay is saved, so it does not cut off at the killing shot.</summary>
    internal static readonly TimeSpan Aftermath = TimeSpan.FromSeconds(3);

    /// <summary>How long to wait for Shift and Ctrl to be let go. Longer would push the start out of the replay.</summary>
    internal static readonly TimeSpan KeysPatience = TimeSpan.FromSeconds(8);

    /// <summary>How long Windows gets to write the clip.</summary>
    internal static readonly TimeSpan WritePatience = TimeSpan.FromSeconds(60);

    private static readonly TimeSpan KeysPoll = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan WritePoll = TimeSpan.FromSeconds(2);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    /// <summary>Whether this PC has an instant replay to save.</summary>
    public bool IsSupported => replay.IsSupported;

    /// <summary>Saves the replay. True when a clip was written.</summary>
    public async Task<bool> SaveAsync()
    {
        if (!replay.IsSupported) return false;
        await Task.Delay(Aftermath, _clock).ConfigureAwait(false);

        var askedAt = _clock.GetUtcNow();
        var request = replay.Request();
        while (request == ReplayRequest.KeysHeld && _clock.GetUtcNow() - askedAt < KeysPatience)
        {
            await Task.Delay(KeysPoll, _clock).ConfigureAwait(false);
            request = replay.Request();
        }
        switch (request)
        {
            case ReplayRequest.GameNotInFront:
                Trace.TraceInformation("Replay: not saved, Star Citizen was not in front.");
                return false;
            case ReplayRequest.KeysHeld:
                Trace.TraceInformation("Replay: not saved, Shift or Ctrl was held the whole time.");
                return false;
        }

        // A blocked key press is not always reported (a game run as administrator), so only the clip counts.
        if (request == ReplayRequest.Sent)
        {
            var sentAt = _clock.GetUtcNow();
            while (_clock.GetUtcNow() - sentAt < WritePatience)
            {
                await Task.Delay(WritePoll, _clock).ConfigureAwait(false);
                if (!replay.HasClipSince(askedAt)) continue;
                Trace.TraceInformation("Replay: saved.");
                UserPrompts.Clear(Area);
                return true;
            }
        }
        Failures.Prompt(Area, Resources.StarCitizenStrings.ReplayNotSaved);
        return false;
    }
}
