using StarCitizen.Community.Wiki;

namespace StarCitizen.Community.Tests;

public class ScCargoLoaderTests
{
    private static readonly ScCargoGrid[] CutlassBlack = [new(4, 5, 2), new(1, 3, 2)];

    [Fact]
    public void FillsTheCutlassBlackAsPlayersDo()
    {
        var load = ScCargoLoader.Fill(CutlassBlack);
        Assert.Equal(46, load.Loaded);
        Assert.Equal([2, 6, 0, 0, 2, 0, 0], ScCargoLoader.Sizes.Select(load.Count));   // 1, 2, 4, 8, 16, 24, 32 SCU
    }

    [Theory]
    [InlineData(8, 15, 4)]
    [InlineData(5, 4, 3)]
    [InlineData(3, 3, 3)]
    [InlineData(1, 5, 4)]
    [InlineData(10, 4, 4)]
    public void FillsAnyGridWithSupportedBoxesThatDoNotOverlap(int width, int length, int height)
    {
        ScCargoGrid[] grids = [new(width, length, height), new(2, 2, 1)];
        var load = ScCargoLoader.Fill(grids);
        Assert.Equal(load.Capacity, load.Loaded);
        AssertSound(load);
    }

    [Fact]
    public void LoadsOnlyWhatWasAskedForAndWhatFits()
    {
        var load = ScCargoLoader.Load(CutlassBlack, scu => scu switch { 24 => 1, 16 => 3, 1 => 4, _ => 0 });
        Assert.Equal((0, 2, 4), (load.Count(24), load.Count(16), load.Count(1)));   // a 24 is longer than the hold
        Assert.Equal(36, load.Loaded);
        AssertSound(load);
    }

    [Fact]
    public void TurnsABoxCrosswiseWhereItDoesNotFitLengthwise()
        => Assert.Equal(3, ScCargoLoader.Load([new(4, 6, 2)], scu => scu == 16 ? 9 : 0).Count(16));

    [Fact]
    public void ReadsTheGridsOfAVehicleAndSkipsTheOnesWithoutCapacity()
    {
        var ship = ScWikiClient.ParseVehicleResponse("""
            {"data":{"name":"Carrack","cargo_grids":[
              {"width":5,"length":6.25,"height":2.5,"scu":40,"max_scu_box":2},
              {"width":1.25,"length":1.25,"height":1.25,"scu":null},
              {"width":"x","length":1.25,"height":1.25,"scu":1}]}}
            """);
        Assert.Equal([new ScCargoGrid(4, 5, 2)], ship!.CargoGrids);
        Assert.False(ship.CargoGridsAgree);   // the last grid has a capacity but no usable size
        Assert.Empty(ScWikiClient.ParseVehicleResponse("""{"data":{"name":"Gladius"}}""")!.CargoGrids);
    }

    [Theory]
    [InlineData(40, true)]
    [InlineData(32, false)]
    public void SaysWhetherAGridsSizeComesToItsCapacity(int scu, bool agree)
        => Assert.Equal(agree, ScWikiClient.ParseVehicleResponse(
            $$"""{"name":"X","cargo_grids":[{"width":5,"length":6.25,"height":2.5,"scu":{{scu}}}]}""")!.CargoGridsAgree);

    [Fact]
    public void RefusesGridsThatAreTooLargeToBeRight()
    {
        ScCargoGrid[] atTheLimit = [new(25, 20, 10)], oneHuge = [new(200, 200, 200)], tooMany = [.. Enumerable.Repeat(new ScCargoGrid(10, 10, 10), 6)];
        Assert.Equal(ScCargoLoader.MaxScu, ScCargoLoader.Fill(atTheLimit).Loaded);
        Assert.False(ScCargoLoader.CanLoad(oneHuge));
        Assert.False(ScCargoLoader.CanLoad(tooMany));
        Assert.False(ScCargoLoader.CanLoad([.. Enumerable.Repeat(new ScCargoGrid(1, 1, 1), ScCargoLoader.MaxGrids + 1)]));
        Assert.Throws<ArgumentException>(() => ScCargoLoader.Fill(oneHuge));
    }

    private static void AssertSound(ScCargoLoad load)
    {
        var cells = new HashSet<(int Grid, int X, int Y, int Z)>();
        foreach (var b in load.Boxes)
        {
            Assert.Equal(b.Scu, b.Width * b.Length * b.Height);
            for (var x = b.X; x < b.X + b.Width; x++)
                for (var z = b.Z; z < b.Z + b.Length; z++)
                    for (var y = b.Y; y < b.Y + b.Height; y++)
                    {
                        var g = load.Grids[b.Grid];
                        Assert.True(x < g.Width && y < g.Height && z < g.Length, "inside the grid");
                        Assert.True(cells.Add((b.Grid, x, y, z)), "no overlap");
                    }
        }
        Assert.All(cells, c => Assert.True(c.Y == 0 || cells.Contains(c with { Y = c.Y - 1 }), "supported"));
    }
}
