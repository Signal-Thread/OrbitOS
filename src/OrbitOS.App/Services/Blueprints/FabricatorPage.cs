using OrbitOS.App.Services.ScreenReading;

namespace OrbitOS.App.Services.Blueprints;

/// <summary>
/// Looks for the fabricator's heading in the top left of the game's window, and while that is there, reads the name of the
/// selected blueprint. The name is all that is kept.
/// </summary>
public sealed class FabricatorPage(BlueprintCatalog catalog) : ScreenPage<string>
{
    /// <inheritdoc />
    internal override bool Look(IScreenReader screen, CancellationToken ct)
    {
        if (screen.Read(FabricatorScreen.Heading) is not { } heading || !FabricatorScreen.IsOpen(heading)) return Closed();
        if (ct.IsCancellationRequested) return false; // turned off meanwhile: don't look again
        Note(screen.Read(FabricatorScreen.Details) is { } details ? FabricatorScreen.SelectedBlueprint(details, catalog) : null, ct);
        return true;
    }
}
