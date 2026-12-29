namespace StarCitizen.Community.Wiki;

/// <summary>One cargo grid of a vehicle, in 1 SCU cells (1.25 m).</summary>
/// <param name="Width">Cells across.</param>
/// <param name="Length">Cells front to back.</param>
/// <param name="Height">Cells that can be stacked.</param>
public sealed record ScCargoGrid(int Width, int Length, int Height)
{
    /// <summary>What the grid holds.</summary>
    public int Scu => Width * Length * Height;
}

/// <summary>A box in its place: <paramref name="X"/> across, <paramref name="Y"/> up, <paramref name="Z"/> along the grid.</summary>
public sealed record ScPlacedBox(int Scu, int Grid, int X, int Y, int Z, int Width, int Length, int Height);

/// <summary>Boxes placed in a vehicle's grids.</summary>
public sealed record ScCargoLoad(IReadOnlyList<ScCargoGrid> Grids, IReadOnlyList<ScPlacedBox> Boxes)
{
    /// <summary>SCU of all the grids together.</summary>
    public int Capacity => Grids.Sum(g => g.Scu);
    /// <summary>SCU of the boxes that found a place.</summary>
    public int Loaded => Boxes.Sum(b => b.Scu);
    /// <summary>How many boxes of this size found a place.</summary>
    public int Count(int scu) => Boxes.Count(b => b.Scu == scu);
}

/// <summary>
/// Places cargo boxes in grids: largest first, each in the lowest free spot where it is fully supported. Boxes stay
/// upright and only turn on the spot. It is a quick fit, not a proof: a very mixed load it can't place might still go in by hand.
/// </summary>
public static class ScCargoLoader
{
    private static readonly (int Scu, int Width, int Length, int Height)[] Boxes =
        [(32, 2, 8, 2), (24, 2, 6, 2), (16, 2, 4, 2), (8, 2, 2, 2), (4, 2, 2, 1), (2, 1, 2, 1), (1, 1, 1, 1)];

    /// <summary>The box sizes in the game, in SCU, smallest first.</summary>
    public static IReadOnlyList<int> Sizes { get; } = [.. Boxes.Select(b => b.Scu).Reverse()];

    /// <summary>
    /// The most SCU of grids worth working on, about twice the largest ship so far (2,200). Anything above is bad data, and
    /// placing it would hold up the app.
    /// </summary>
    public const int MaxScu = 5_000;

    /// <summary>The most separate grids worth working on; the largest ships have about 30.</summary>
    public const int MaxGrids = 200;

    /// <summary>Whether the grids are within <see cref="MaxScu"/> and <see cref="MaxGrids"/>. The other methods refuse larger ones.</summary>
    public static bool CanLoad(IReadOnlyList<ScCargoGrid> grids) => grids.Count <= MaxGrids && grids.Sum(g => (long)g.Width * g.Length * g.Height) <= MaxScu;

    /// <summary>The largest boxes that fit, then smaller ones until the grids are full.</summary>
    public static ScCargoLoad Fill(IReadOnlyList<ScCargoGrid> grids) => Load(grids, _ => int.MaxValue);

    /// <summary>Places up to <paramref name="wanted"/>(size) boxes of each size.</summary>
    public static ScCargoLoad Load(IReadOnlyList<ScCargoGrid> grids, Func<int, int> wanted)
    {
        if (!CanLoad(grids)) throw new ArgumentException($"More than {MaxScu} SCU of cargo grids.", nameof(grids));
        var taken = grids.Select(g => new bool[g.Width, g.Height, g.Length]).ToList();
        var placed = new List<ScPlacedBox>();
        foreach (var box in Boxes)
        {
            var left = wanted(box.Scu);
            for (var i = 0; i < grids.Count; i++)
                for (var y = 0; y + box.Height <= grids[i].Height; y++)
                    for (var z = 0; z < grids[i].Length; z++)
                        for (var x = 0; x < grids[i].Width; x++)
                            foreach (var crosswise in new[] { false, true })
                            {
                                if (left <= 0) break;
                                var (w, l) = crosswise ? (box.Length, box.Width) : (box.Width, box.Length);
                                if (!Fits(taken[i], x, y, z, w, l, box.Height)) continue;
                                foreach (var (cx, cy, cz) in Cells(x, y, z, w, l, box.Height)) taken[i][cx, cy, cz] = true;
                                placed.Add(new(box.Scu, i, x, y, z, w, l, box.Height));
                                left--;
                            }
        }
        return new(grids, placed);
    }

    private static bool Fits(bool[,,] taken, int x, int y, int z, int width, int length, int height)
        => x + width <= taken.GetLength(0) && z + length <= taken.GetLength(2)
           && Cells(x, y, z, width, length, height).All(c => !taken[c.X, c.Y, c.Z] && (c.Y > y || y == 0 || taken[c.X, y - 1, c.Z]));

    private static IEnumerable<(int X, int Y, int Z)> Cells(int x, int y, int z, int width, int length, int height)
    {
        for (var cy = y; cy < y + height; cy++)
            for (var cz = z; cz < z + length; cz++)
                for (var cx = x; cx < x + width; cx++)
                    yield return (cx, cy, cz);
    }
}
