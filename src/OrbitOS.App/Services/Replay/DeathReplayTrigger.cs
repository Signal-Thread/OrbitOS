namespace OrbitOS.App.Services.Replay;

/// <summary>
/// Decides when being downed or killed is worth a replay: once per incident. Being downed is what the replay should
/// show, and bleeding out can take minutes, so the death that follows it saves nothing more.
/// </summary>
public sealed class DeathReplayTrigger
{
    /// <summary>Telemetry and Game.log can both report one moment, and the replay covers about this long anyway.</summary>
    internal static readonly TimeSpan SameMoment = TimeSpan.FromSeconds(30);

    /// <summary>
    /// A death this long after being downed is a new incident even if nothing said the player recovered, which
    /// Game.log alone never does.
    /// </summary>
    internal static readonly TimeSpan LongestBleedOut = TimeSpan.FromMinutes(10);

    private DateTimeOffset? _lastSaved;
    private DateTimeOffset? _downedAt;
    private DateTimeOffset? _lastDeathAt;

    /// <summary>The player was downed. True: save a replay.</summary>
    public bool Downed(DateTimeOffset now)
    {
        var save = !IsSameMoment(now);
        _downedAt = now; // also when already saved: the bleeding out starts here
        if (save) _lastSaved = now;
        return save;
    }

    /// <summary>The player died. True: save a replay.</summary>
    public bool Died(DateTimeOffset now)
    {
        var bledOut = _downedAt is { } downed && now - downed < LongestBleedOut;
        // The other source's report of a death that saved nothing (a bleed-out) must save nothing either.
        var sameDeath = _lastDeathAt is { } last && now - last < SameMoment;
        _downedAt = null;
        _lastDeathAt = now;
        if (bledOut || sameDeath || IsSameMoment(now)) return false;
        _lastSaved = now;
        return true;
    }

    /// <summary>The player respawned: the next death is a new one.</summary>
    public void Respawned() => _downedAt = null;

    /// <summary>
    /// The player has most of their health. Some time after being downed that means they were revived; right after it,
    /// the reading may still be from before.
    /// </summary>
    public void Healthy(DateTimeOffset now)
    {
        if (!IsSameMoment(now)) _downedAt = null;
    }

    private bool IsSameMoment(DateTimeOffset now) => _lastSaved is { } last && now - last < SameMoment;
}
