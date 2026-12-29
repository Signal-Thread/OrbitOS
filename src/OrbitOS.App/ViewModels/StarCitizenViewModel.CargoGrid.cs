using StarCitizen.Community.Wiki;

namespace OrbitOS.App.ViewModels;

// The Cargo grid card: ship lookups go to the Star Citizen Wiki; developer mode has one sample ship.
public sealed partial class StarCitizenViewModel
{
    private static readonly ScShipSpecs SampleCargoShip = ScWikiClient.ParseVehicleResponse("""
        {"name":"Cutlass Black","cargo_grids":[{"width":5,"length":6.25,"height":2.5,"scu":40},{"width":1.25,"length":3.75,"height":2.5,"scu":6}]}
        """)!;

    /// <summary>A ship's cargo grids and the boxes that fit in them.</summary>
    public ScCargoGridViewModel CargoGrid { get; private set; } = null!;

    private void InitCargoGrid() => CargoGrid = new ScCargoGridViewModel(
        name => _runningDev
            ? Task.FromResult(SampleCargoShip.Name.Contains(name, StringComparison.OrdinalIgnoreCase) ? SampleCargoShip : null)
            : Wiki.Value.GetVehicleAsync(name),
        () => _runningDev || _settings().UseCommunityData ? null : "Online lookups are off in Settings.");

    /// <summary>On start: nothing until a ship is known, or the sample one.</summary>
    private void ShowCargoGrid()
    {
        CargoGrid.Reset();
        if (_runningDev) CargoGrid.OwnShipFound(SampleCargoShip);
    }
}
