using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using StarCitizen.Community.Wiki;

namespace OrbitOS.App.Views;

/// <summary>
/// Draws a loaded cargo grid from an angle (isometric), each box with its size on it. Several grids stand next to each
/// other, because where they sit in the ship is not known.
/// </summary>
public sealed class CargoGridView : Control
{
    private const double MaxHeightPx = 320, MaxCell = 34;
    private static readonly double Cos30 = Math.Sqrt(3) / 2;

    /// <summary>Defines <see cref="Load"/>.</summary>
    public static readonly StyledProperty<ScCargoLoad?> LoadProperty = AvaloniaProperty.Register<CargoGridView, ScCargoLoad?>(nameof(Load));
    /// <summary>Defines <see cref="Small"/>.</summary>
    public static readonly StyledProperty<ISolidColorBrush?> SmallProperty = AvaloniaProperty.Register<CargoGridView, ISolidColorBrush?>(nameof(Small));
    /// <summary>Defines <see cref="Large"/>.</summary>
    public static readonly StyledProperty<ISolidColorBrush?> LargeProperty = AvaloniaProperty.Register<CargoGridView, ISolidColorBrush?>(nameof(Large));
    /// <summary>Defines <see cref="Floor"/>.</summary>
    public static readonly StyledProperty<IBrush?> FloorProperty = AvaloniaProperty.Register<CargoGridView, IBrush?>(nameof(Floor));
    /// <summary>Defines <see cref="Edge"/>.</summary>
    public static readonly StyledProperty<IBrush?> EdgeProperty = AvaloniaProperty.Register<CargoGridView, IBrush?>(nameof(Edge));

    /// <summary>The grids and boxes to draw.</summary>
    public ScCargoLoad? Load { get => GetValue(LoadProperty); set => SetValue(LoadProperty, value); }
    /// <summary>Colour of the smallest box; sizes in between are mixed with <see cref="Large"/>.</summary>
    public ISolidColorBrush? Small { get => GetValue(SmallProperty); set => SetValue(SmallProperty, value); }
    /// <summary>Colour of the largest box.</summary>
    public ISolidColorBrush? Large { get => GetValue(LargeProperty); set => SetValue(LargeProperty, value); }
    /// <summary>The empty grid.</summary>
    public IBrush? Floor { get => GetValue(FloorProperty); set => SetValue(FloorProperty, value); }
    /// <summary>Lines, and the sizes on the boxes.</summary>
    public IBrush? Edge { get => GetValue(EdgeProperty); set => SetValue(EdgeProperty, value); }

    // The scene in cells: where each grid starts, the boxes farthest first, and the drawing's bounds at one pixel a cell.
    private List<(int X, int Z)> _origins = [];
    private List<ScPlacedBox> _boxes = [];
    private Rect _scene;

    static CargoGridView()
    {
        AffectsMeasure<CargoGridView>(LoadProperty);
        AffectsRender<CargoGridView>(LoadProperty, SmallProperty, LargeProperty, FloorProperty, EdgeProperty);
    }

    /// <inheritdoc />
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != LoadProperty) return;
        var grids = Load?.Grids ?? [];
        _origins = Arrange(grids);
        _boxes = FarthestFirst((Load?.Boxes ?? []).Select(b => b with { X = b.X + _origins[b.Grid].X, Z = b.Z + _origins[b.Grid].Z }).ToList());
        _scene = default;
        for (var i = 0; i < grids.Count; i++)
        {
            var ((x, z), g) = (_origins[i], grids[i]);
            var corners = new Rect(Project(x, 0, z + g.Length).X, Project(x, g.Height, z).Y, (g.Width + g.Length) * Cos30, (g.Width + g.Length) * 0.5 + g.Height);
            _scene = i == 0 ? corners : _scene.Union(corners);
        }
    }

    /// <summary>Grids in rows with a cell between them, so that a ship with many stays about as deep as it is wide.</summary>
    internal static List<(int X, int Z)> Arrange(IReadOnlyList<ScCargoGrid> grids)
    {
        var rowWidth = Math.Sqrt(grids.Sum(g => (g.Width + 1.0) * (g.Length + 1)));
        int x = 0, z = 0, depth = 0;
        var origins = new List<(int, int)>();
        foreach (var g in grids)
        {
            if (x > 0 && x + g.Width > rowWidth) (x, z, depth) = (0, z + depth + 1, 0);
            origins.Add((x, z));
            x += g.Width + 1;
            depth = Math.Max(depth, g.Length);
        }
        return origins;
    }

    /// <summary>Drawing order: every box after the ones it can hide.</summary>
    internal static List<ScPlacedBox> FarthestFirst(IReadOnlyList<ScPlacedBox> boxes)
    {
        static bool Behind(ScPlacedBox a, ScPlacedBox b) => a.X + a.Width <= b.X || a.Z + a.Length <= b.Z || a.Y + a.Height <= b.Y;
        // A box can only hide one whose far corner is farther than its own near corner, so each scan stops early.
        var sorted = boxes.OrderBy(b => b.X + b.Y + b.Z).ToArray();
        var ordered = new List<ScPlacedBox>(sorted.Length);
        var done = new bool[sorted.Length];
        var first = 0;
        void Visit(int index)
        {
            if (done[index]) return;
            done[index] = true;
            var box = sorted[index];
            var near = box.X + box.Width + box.Y + box.Height + box.Z + box.Length;
            while (first < sorted.Length && done[first]) first++;
            // Behind in one direction and in front in another: they don't overlap on screen.
            for (var i = first; i < sorted.Length && sorted[i].X + sorted[i].Y + sorted[i].Z < near; i++)
                if (!done[i] && Behind(sorted[i], box) && !Behind(box, sorted[i])) Visit(i);
            ordered.Add(box);
        }
        for (var i = 0; i < sorted.Length; i++) Visit(i);
        return ordered;
    }

    private static Point Project(double x, double y, double z) => new((x - z) * Cos30, (x + z) * 0.5 - y);

    private double Scale(double width) => _scene.Width <= 0 ? 0 : Math.Min(MaxCell, Math.Min((width - 2) / _scene.Width, (MaxHeightPx - 2) / _scene.Height));

    /// <inheritdoc />
    protected override Size MeasureOverride(Size availableSize)
    {
        var scale = Scale(availableSize.Width);
        return scale <= 0 ? default : new Size(_scene.Width * scale + 2, _scene.Height * scale + 2);
    }

    /// <inheritdoc />
    public override void Render(DrawingContext context)
    {
        base.Render(context);
        var scale = Scale(Bounds.Width);
        if (Load is not { } load || scale <= 0 || Small is not { } small || Large is not { } large) return;
        var offset = new Point((Bounds.Width - _scene.Width * scale) / 2 - _scene.X * scale, 1 - _scene.Y * scale);
        Point At(double x, double y, double z) => Project(x, y, z) * scale + offset;

        var line = new Pen(Edge, 1, lineJoin: PenLineJoin.Round);
        using (context.PushOpacity(0.5))
            for (var i = 0; i < load.Grids.Count; i++)
            {
                var ((x, z), g) = (_origins[i], load.Grids[i]);
                Face(context, Floor, line, At(x, 0, z), At(x + g.Width, 0, z), At(x + g.Width, 0, z + g.Length), At(x, 0, z + g.Length));
                for (var c = 1; c < g.Width; c++) context.DrawLine(line, At(x + c, 0, z), At(x + c, 0, z + g.Length));
                for (var c = 1; c < g.Length; c++) context.DrawLine(line, At(x, 0, z + c), At(x + g.Width, 0, z + c));
            }

        var looks = ScCargoLoader.Sizes.Select((scu, i) => (scu, color: Mix(small.Color, large.Color, i / (ScCargoLoader.Sizes.Count - 1.0))))
            .ToDictionary(s => s.scu, s => (Top: Shade(s.color, 1), Left: Shade(s.color, 0.75), Right: Shade(s.color, 0.55), Text: new FormattedText(
                s.scu.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, Math.Clamp(scale * 0.6, 9, 14), Edge)));
        for (var i = 0; i < _boxes.Count; i++)
        {
            var b = _boxes[i];
            var look = looks[b.Scu];
            var (x1, y1, z1) = (b.X + b.Width, b.Y + b.Height, b.Z + b.Length);
            var (cx, cy, cz) = (b.X + b.Width / 2.0, b.Y + b.Height / 2.0, b.Z + b.Length / 2.0);
            var (left, right, near, front) = (At(b.X, y1, z1), At(x1, y1, b.Z), At(x1, y1, z1), At(x1, b.Y, z1));
            Side(look.Top, (cx, y1, cz), At(b.X, y1, b.Z), right, near, left);
            Side(look.Left, (cx, cy, z1), left, near, front, At(b.X, b.Y, z1));
            Side(look.Right, (x1, cy, cz), near, right, At(x1, b.Y, b.Z), front);

            void Side(IBrush brush, (double X, double Y, double Z) middle, params Point[] corners)
            {
                Face(context, brush, line, corners);
                if (scale < 14) return;
                // Half the label's width, as a step to the right on screen. A label partly behind another box is left out.
                var step = look.Text.Width / (4 * Cos30 * scale);
                if (IsHidden(i, middle.X - step, middle.Y, middle.Z + step) || IsHidden(i, middle.X + step, middle.Y, middle.Z - step)) return;
                context.DrawText(look.Text, At(middle.X, middle.Y, middle.Z) - new Point(look.Text.Width / 2, look.Text.Height / 2));
            }
        }
    }

    /// <summary>Whether a box drawn after number <paramref name="index"/> covers this point: the line of sight runs along (1, 1, 1).</summary>
    private bool IsHidden(int index, double x, double y, double z)
    {
        for (var i = index + 1; i < _boxes.Count; i++)
        {
            var b = _boxes[i];
            var enter = Math.Max(b.X - x, Math.Max(b.Y - y, b.Z - z));
            var leave = Math.Min(b.X + b.Width - x, Math.Min(b.Y + b.Height - y, b.Z + b.Length - z));
            if (leave - enter > 1e-6) return true;
        }
        return false;
    }

    private static void Face(DrawingContext context, IBrush? fill, IPen line, params Point[] corners)
        => context.DrawGeometry(fill, line, new PolylineGeometry(corners, isFilled: true));

    private static Color Mix(Color a, Color b, double t)
        => Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    private static SolidColorBrush Shade(Color c, double light) => new(Color.FromRgb((byte)(c.R * light), (byte)(c.G * light), (byte)(c.B * light)));
}
