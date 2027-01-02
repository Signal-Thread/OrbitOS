using System.Text.RegularExpressions;

namespace OrbitOS.App.Services.Blueprints;

/// <summary>A line of text read off the screen, and where it was (pixels in the picture it came from).</summary>
public readonly record struct ScreenLine(string Text, double Left, double Top, double Right, double Bottom)
{
    /// <summary>The height of its middle.</summary>
    public double Middle => (Top + Bottom) / 2;
}

/// <summary>A part of the game's window, as fractions of its width and height.</summary>
public readonly record struct ScreenArea(double Left, double Top, double Right, double Bottom);

/// <summary>What is selected at the fabricator.</summary>
/// <param name="Name">The blueprint; when it is not <paramref name="Known"/>, the text read where its name should be, or "".</param>
/// <param name="Known">The name is that of a blueprint.</param>
public sealed record FabricatorSelection(string Name, bool Known);

/// <summary>What the fabricator's screen says. The game moves the camera so that the screen fills most of the window.</summary>
public static partial class FabricatorScreen
{
    /// <summary>Where the heading "FABRICATION KIOSK" is.</summary>
    public static readonly ScreenArea Heading = new(0, 0, 0.5, 0.25);

    /// <summary>Where the selected blueprint's name is, above its statistics.</summary>
    public static readonly ScreenArea Details = new(0.5, 0.3, 1, 0.72);

    /// <summary>The part of <see cref="Details"/> where it is in a wide window. Half the text, so it is read in half the time.</summary>
    public static readonly ScreenArea Name = new(0.5, 0.38, 1, 0.62);

    private const string HeadingText = "FABRICATIONKIOSK", StatisticsText = "STATISTICS";

    /// <summary>Whether the fabricator's heading is among the lines.</summary>
    public static bool IsOpen(IEnumerable<ScreenLine> heading) => heading.Any(l =>
    {
        var text = BlueprintCatalog.Plain(l.Text);
        return text.Length >= HeadingText.Length - 2
            && BlueprintCatalog.Distance(text[..Math.Min(text.Length, HeadingText.Length)], HeadingText) <= 3;
    });

    /// <summary>
    /// What is selected, or null when nothing is. From the bottom up the panel has the heading STATISTICS, one line with the
    /// category and tier, and the name on one or more lines, all starting at the same place.
    /// </summary>
    /// <param name="details">The lines read.</param>
    /// <param name="catalog">The blueprints there are.</param>
    /// <param name="isPart">
    /// The picture was <see cref="Name"/>, so lines may be missing above it. A name that starts so close to its top that one
    /// could be is not trusted: the last line of a name can be another blueprint ("Whiteout").
    /// </param>
    public static FabricatorSelection? Selected(IReadOnlyList<ScreenLine> details, BlueprintCatalog catalog, bool isPart = false)
    {
        var headings = details.Where(l => BlueprintCatalog.Distance(BlueprintCatalog.Plain(l.Text), StatisticsText) <= 2).ToList();
        if (headings.Count != 1) return null;
        var statistics = headings[0];
        var height = statistics.Bottom - statistics.Top;
        var above = details.Where(l => l.Middle < statistics.Middle - height / 2 && Math.Abs(l.Left - statistics.Left) < 2 * height)
            .OrderByDescending(l => l.Middle).ToList();

        // Further up it is not the category: that line was missed, and half a name could pass for another blueprint.
        if (above.Count < 2 || statistics.Middle - above[0].Middle > 1.8 * height) return new("", false);
        var name = new List<string>();
        var cutOff = false;
        var below = above[0];
        foreach (var line in above.Skip(1).Take(3))
        {
            if (below.Middle - line.Middle > 2 * height) break;
            // A long name runs into the label to its right, and the two are read as one line.
            var text = TimeLabel().Replace(line.Text, "");
            if (name.Count == 0) cutOff = text.Length < line.Text.Length;
            name.Insert(0, text);
            below = line;
        }
        // A line above is at most twice the height away, and half of it reaches further up.
        if (isPart && below.Middle < 2.5 * height) return new("", false);
        var read = string.Join(' ', name);
        return catalog.Match(read, cutOff) is { } blueprint ? new(blueprint, true) : new(read.Trim(), false);
    }

    /// <summary>"Fabrication Time:" or "Crafting time", without the first letters that the name covers, and the letter mixed up with them.</summary>
    [GeneratedRegex(@".?(?:f?a?b?r?i?cation|c?r?a?fting)\s*time.*$", RegexOptions.IgnoreCase)]
    private static partial Regex TimeLabel();
}
