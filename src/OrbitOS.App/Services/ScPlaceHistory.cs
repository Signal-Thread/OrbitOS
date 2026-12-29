namespace OrbitOS.App.Services;

/// <summary>
/// Where live telemetry put the player, and when. Game.log says when a trade was made but not where, and its lines are
/// read a moment later, so the place now is not good enough: the player may have moved, or telemetry may have dropped.
/// Kept in memory only, for this session.
/// </summary>
internal sealed class ScPlaceHistory
{
    /// <summary>How far apart two readings of the same place may be, and how long the last one still holds.</summary>
    internal static readonly TimeSpan Grace = TimeSpan.FromSeconds(5);
    private const int MaxSpans = 100;

    private readonly List<(IReadOnlyList<string> Place, DateTimeOffset From, DateTimeOffset To)> _spans = [];
    private bool _open;

    /// <summary>Live telemetry just said that the player is here.</summary>
    /// <param name="place">The place, outermost first. Empty: telemetry does not know.</param>
    /// <param name="at">When that frame arrived.</param>
    public void Observe(IReadOnlyList<string> place, DateTimeOffset at)
    {
        if (place.Count == 0) { Interrupt(); return; }
        if (_open && _spans[^1] is var last && at >= last.To && at - last.To <= Grace && last.Place.SequenceEqual(place, StringComparer.Ordinal))
        {
            _spans[^1] = last with { To = at };
            return;
        }
        _spans.Add((place, at, at));
        if (_spans.Count > MaxSpans) _spans.RemoveAt(0);
        _open = true;
    }

    /// <summary>Telemetry dropped, stalled or left the game world: where the player is from here on is not known.</summary>
    public void Interrupt() => _open = false;

    /// <summary>Forgets everything (another session or mode).</summary>
    public void Clear()
    {
        _spans.Clear();
        _open = false;
    }

    /// <summary>Where telemetry put the player at this time, or null when it did not say or that could be out of date.</summary>
    public IReadOnlyList<string>? At(DateTimeOffset time)
    {
        for (var i = _spans.Count - 1; i >= 0; i--)
        {
            var (place, from, to) = _spans[i];
            if (time < from) continue;
            // Only the span that is still going on reaches past its last frame.
            var end = _open && i == _spans.Count - 1 ? to + Grace : to;
            return time <= end ? place : null;
        }
        return null;
    }
}
