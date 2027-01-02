using OrbitOS.App.Services.ScreenReading;

namespace OrbitOS.App.Services.Blueprints;

/// <summary>
/// Looks for the fabricator's heading in the top left of the game's window, and while the fabricator is open, reads the name
/// of the selected blueprint. The name, or the text in its place, is all that is kept.
/// </summary>
public sealed class FabricatorPage(BlueprintCatalog catalog) : ScreenPage<FabricatorSelection>
{
    /// <summary>
    /// How long after it read the name it does so again, and after the game was not in front it checks whether it is now,
    /// which takes no picture.
    /// </summary>
    internal static readonly TimeSpan NamePause = TimeSpan.FromMilliseconds(400);

    /// <summary>How many looks in a row may leave out the heading.</summary>
    private const int MaxLooksWithoutHeading = 2;

    // Only the one that looks uses these.
    private CancellationToken _turnedOn;
    private FabricatorSelection? _last, _reported;
    private int _looksWithoutHeading;
    private TimeSpan _pause = ScreenReaders.WaitingPause;

    /// <inheritdoc />
    internal override TimeSpan Pause => _pause;

    /// <inheritdoc />
    internal override bool Look(IScreenReader screen, CancellationToken ct)
    {
        if (ct != _turnedOn)
        {
            _turnedOn = ct;
            Closed(ScreenReaders.WaitingPause);   // nothing is known from before it was turned off
        }
        // While a blueprint stays selected, most looks leave out the heading: reading it takes time in which the player's
        // next choice would go unread. Another screen can look like the panel, so it is never left out for long.
        var checkedNow = _last is not { Known: true } || _looksWithoutHeading >= MaxLooksWithoutHeading;
        if (checkedNow && HeadingIsThere(screen) is var there and not true) return Closed(there is null ? NamePause : ScreenReaders.WaitingPause);
        if (!checkedNow) _looksWithoutHeading++;
        _pause = NamePause;

        // Read the same twice in a row: the first look can catch the screen as it changes. The second is taken at once,
        // because the player may be clicking through the list.
        for (var read = 0; read < 2; read++)
        {
            if (ct.IsCancellationRequested) return false; // turned off meanwhile: don't look again
            if (!TryRead(screen, ct, out var selected)) return Closed(NamePause);
            var same = selected == _last;
            _last = selected;
            if (selected is null || selected == _reported) break;
            if (!same) continue;
            if (!checkedNow)
            {
                if (ct.IsCancellationRequested) return false;
                // Nothing new is reported from a screen that is not the fabricator. When the player has just left the game
                // there is no telling, and a blueprint still counts.
                var still = HeadingIsThere(screen);
                if (still is null && selected.Known) Publish(selected, ct);
                if (still is not true) return Closed(still is null ? NamePause : ScreenReaders.WaitingPause);
                _pause = TimeSpan.Zero;   // that took as long as a pause
            }
            _reported = selected;
            Publish(selected, ct);
            break;
        }
        if (_looksWithoutHeading >= MaxLooksWithoutHeading) _pause = TimeSpan.Zero;   // the next look takes longer
        return true;
    }

    /// <summary>Whether the fabricator's heading is on the screen, or null when the game is not in front.</summary>
    private bool? HeadingIsThere(IScreenReader screen)
    {
        _looksWithoutHeading = 0;
        return screen.Read(FabricatorScreen.Heading) is { } heading ? FabricatorScreen.IsOpen(heading) : null;
    }

    /// <summary>Reads what is selected. False when the game is not in front any more.</summary>
    private bool TryRead(IScreenReader screen, CancellationToken ct, out FabricatorSelection? selected)
    {
        selected = null;
        if (screen.Read(FabricatorScreen.Name) is not { } name) return false;
        selected = FabricatorScreen.Selected(name, catalog, isPart: true);
        if (selected is { Known: true } || ct.IsCancellationRequested) return true;
        // Not there, or not all of it: the name has more lines, or the window another shape.
        if (screen.Read(FabricatorScreen.Details) is not { } details) return false;
        selected = FabricatorScreen.Selected(details, catalog) ?? selected;
        return true;
    }

    /// <summary>The fabricator is not open, so what is selected next is news again.</summary>
    private bool Closed(TimeSpan pause)
    {
        _last = _reported = null;
        _pause = pause;
        return false;
    }
}
