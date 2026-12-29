using OrbitOS.App.Services;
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
        => new((name, _) => Task.FromResult(new[] { Cutlass, Titan, Gladius }.FirstOrDefault(s => s.Name == name)), new OnlineLookups(() => blocked));

    private static string[] Counts(ScCargoGridViewModel vm) => [.. vm.Counts.Select(c => c.Text)];

    [Fact]
    public void A_ship_starts_full_and_follows_the_counts()
    {
        var vm = Card();
        vm.OwnShipFound(Cutlass);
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
        vm.OwnShipFound(Cutlass);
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
    public async Task Another_ship_never_shows_the_old_ones_grid()
    {
        var vm = Card();
        vm.OwnShipChanged("DRAK_Cutlass_Black");
        vm.OwnShipFound(Cutlass);
        vm.Counts[4].Text = "1";

        // Out of the ship, to load it: it stays, marked, and so do the counts, also after boarding it again.
        vm.OwnShipChanged(null);
        Assert.Equal(("Cutlass Black", "The ship you flew last.", "1"), (vm.Ship, vm.Status, vm.Counts[4].Text));
        vm.OwnShipChanged("DRAK_Cutlass_Black");
        vm.OwnShipFound(Cutlass);
        Assert.Equal(("", "1"), (vm.Status, vm.Counts[4].Text));

        vm.OwnShipChanged("AEGS_Unknown");
        Assert.Equal(("", null), (vm.Ship, vm.Load));
        vm.OwnShipFound(null);
        Assert.Null(vm.Load);
        Assert.Contains("not found", vm.Status, StringComparison.Ordinal);
        vm.OwnShipChanged(null);
        Assert.Null(vm.Load);

        // A ship the player looked up is theirs to clear.
        vm.Query = "Avenger Titan";
        await vm.FindCommand.ExecuteAsync(null);
        vm.OwnShipChanged("DRAK_Cutlass_Black");
        Assert.Equal("Avenger Titan", vm.Ship);
    }

    [Fact]
    public async Task A_late_answer_is_dropped_after_the_name_changed_or_lookups_were_turned_off()
    {
        var gate = new TaskCompletionSource<ScShipSpecs?>();
        string? blocked = null;
        var vm = new ScCargoGridViewModel((_, _) => gate.Task, new OnlineLookups(() => blocked));
        vm.OwnShipFound(Titan);

        vm.Query = "Cutlass Black";
        var lookup = vm.FindCommand.ExecuteAsync(null);
        vm.Query = "Cat";
        gate.SetResult(Cutlass);
        await lookup;
        Assert.Equal(("Avenger Titan", ""), (vm.Ship, vm.Status));

        gate = new();
        lookup = vm.FindCommand.ExecuteAsync(null);
        blocked = "Off.";
        gate.SetResult(Cutlass);
        await lookup;
        Assert.Equal(("Avenger Titan", "Off."), (vm.Ship, vm.Status));

        vm.OwnShipFound(Cutlass);
        Assert.Equal(("", "Off."), (vm.Ship, vm.Status));
    }

    [Fact]
    public void Doubtful_data_is_said_to_be_and_impossible_data_is_not_loaded()
    {
        var vm = Card();
        vm.OwnShipFound(Cutlass with { CargoScu = 40, CargoGridsAgree = false });
        Assert.Equal("46 / ≈ 46 SCU", vm.Capacity);
        Assert.Contains("(40 SCU), so this is a rough estimate", vm.Status, StringComparison.Ordinal);

        vm.OwnShipFound(Ship("Bad", new ScCargoGrid(200, 200, 200)));
        vm.FillCommand.Execute(null);
        Assert.Null(vm.Load);
        Assert.Contains("too large", vm.Status, StringComparison.Ordinal);
    }

    [Fact]
    public void Boxes_are_drawn_after_the_ones_they_hide()
    {
        var order = CargoGridView.FarthestFirst([new(1, 0, 0, 1, 0, 1, 1, 1), new(1, 0, 1, 0, 0, 1, 1, 1), new(1, 0, 0, 0, 0, 1, 1, 1)]);
        Assert.Equal((0, 0), (order[0].X, order[0].Y));
        // The largest load there can be, one box a cell: nothing is lost, and nothing hidden is drawn over its cover.
        var full = CargoGridView.FarthestFirst(ScCargoLoader.Load([new(25, 20, 10)], scu => scu == 1 ? int.MaxValue : 0).Boxes);
        Assert.Equal(ScCargoLoader.MaxScu, full.Distinct().Count());
        Assert.Equal((24, 9, 19), (full[^1].X, full[^1].Y, full[^1].Z));
        // Many grids wrap into rows instead of one long line.
        Assert.True(CargoGridView.Arrange([.. Enumerable.Repeat(new ScCargoGrid(4, 4, 4), 20)]).Max(o => o.X) < 40);
    }
}
