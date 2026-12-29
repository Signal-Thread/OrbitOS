using OrbitOS.App.ViewModels;
using OrbitOS.App.Views;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Tests;

/// <summary>The Cargo grid card: a ship fills up by itself, counts can be changed, and a looked-up ship stays.</summary>
public sealed class CargoGridCardTests
{
    private static ScShipSpecs Ship(string name, params ScCargoGrid[] grids)
        => ScWikiClient.ParseVehicleResponse($$"""{"name":"{{name}}"}""")! with { CargoGrids = grids };

    private static readonly ScShipSpecs Cutlass = Ship("Cutlass Black", new(4, 5, 2), new(1, 3, 2)), Titan = Ship("Avenger Titan", new ScCargoGrid(2, 4, 1)),
        Gladius = Ship("Gladius");

    private static ScCargoGridViewModel Card(string? blocked = null)
        => new(name => Task.FromResult(new[] { Cutlass, Titan, Gladius }.FirstOrDefault(s => s.Name == name)), () => blocked);

    private static string[] Counts(ScCargoGridViewModel vm) => [.. vm.Counts.Select(c => c.Text)];

    [Fact]
    public void A_ship_starts_full_and_follows_the_counts()
    {
        var vm = Card();
        vm.UseOwnShip(Cutlass);
        Assert.Equal(["2", "6", "0", "0", "2", "0", "0"], Counts(vm));
        Assert.Equal("Cutlass Black 46 / 46 SCU", vm.Summary);

        vm.Counts[4].Text = "3";
        Assert.Equal("No room found for 1 × 16 SCU", vm.LeftOver);
        vm.Counts[4].Text = "";
        Assert.Equal(("14 / 46 SCU", ""), (vm.Capacity, vm.LeftOver));

        vm.ClearCommand.Execute(null);
        Assert.Equal(0, vm.Load!.Loaded);
        vm.FillCommand.Execute(null);
        Assert.Equal(100, vm.Percent);
    }

    [Fact]
    public async Task A_looked_up_ship_stays_until_the_name_is_cleared()
    {
        var vm = Card();
        vm.Query = "Avenger Titan";
        await vm.FindCommand.ExecuteAsync(null);
        vm.UseOwnShip(Cutlass);
        Assert.Equal("Avenger Titan", vm.Ship);

        vm.Query = "";
        await vm.FindCommand.ExecuteAsync(null);
        Assert.Equal("Cutlass Black", vm.Ship);
    }

    [Fact]
    public async Task Says_why_there_is_nothing_to_show()
    {
        var vm = Card();
        vm.Query = "Gladius";
        await vm.FindCommand.ExecuteAsync(null);
        Assert.Null(vm.Load);
        Assert.Contains("no cargo grid", vm.Status, StringComparison.Ordinal);

        var off = Card("Off.");
        off.Query = "Avenger Titan";
        await off.FindCommand.ExecuteAsync(null);
        Assert.Equal(("Off.", ""), (off.Status, off.Ship));
    }

    [Fact]
    public void Boxes_are_drawn_after_the_ones_they_hide()
    {
        var order = CargoGridView.FarthestFirst([new(1, 0, 0, 1, 0, 1, 1, 1), new(1, 0, 1, 0, 0, 1, 1, 1), new(1, 0, 0, 0, 0, 1, 1, 1)]);
        Assert.Equal((0, 0), (order[0].X, order[0].Y));
        // Many grids wrap into rows instead of one long line.
        Assert.True(CargoGridView.Arrange([.. Enumerable.Repeat(new ScCargoGrid(4, 4, 4), 20)]).Max(o => o.X) < 40);
    }
}
