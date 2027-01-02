using System.Globalization;
using System.Text.RegularExpressions;
using OrbitOS.App.Services.Blueprints;
using OrbitOS.App.Services.ScreenReading;

namespace OrbitOS.App.Services.Mining;

/// <summary>A refinery job that is running.</summary>
/// <param name="Materials">What it makes, with the amount where that could be read: "Gold 1,200 cSCU"; "" when none could.</param>
/// <param name="Left">How long it still takes.</param>
public sealed record RefineryJobReading(string Materials, TimeSpan Left);

/// <summary>What a refinery's terminal says.</summary>
public sealed record RefineryReading(string Station, IReadOnlyList<RefineryJobReading> Jobs);

/// <summary>
/// The refinery's terminal: REFINEMENT CENTER with the station's name to its left, and a panel for each job, side by side,
/// with its materials and below them TIME REMAINING, or WORK ORDER COMPLETE. With many of them it scrolls sideways.
/// </summary>
public static partial class RefineryScreen
{
    /// <summary>Where the heading is.</summary>
    public static readonly ScreenArea Heading = new(-0.40, 0.05, 0.40, 0.28) { FromCentre = true };

    /// <summary>The whole terminal.</summary>
    public static readonly ScreenArea Page = new(-0.75, 0.05, 0.75, 0.92) { FromCentre = true, Detail = 1600 };

    private const string HeadingText = "REFINEMENTCENTER", TimeText = "TIMEREMAINING";

    /// <summary>Whether the terminal is open.</summary>
    public static bool IsOpen(IReadOnlyList<ScreenLine> lines) => lines.Any(IsHeading);

    private static bool IsHeading(ScreenLine line) => Ends(line.Text, HeadingText);

    private static bool Ends(string text, string word)
    {
        var plain = BlueprintCatalog.Plain(text);
        return plain.Length >= word.Length - 1 && BlueprintCatalog.Distance(plain[Math.Max(0, plain.Length - word.Length)..], word) <= 2;
    }

    /// <summary>The jobs that are running, or null when none can be told for certain.</summary>
    public static RefineryReading? Read(IReadOnlyList<ScreenLine> lines)
    {
        if (lines.Where(IsHeading).Take(2).ToList() is not [var heading]) return null;

        var clocks = lines.Where(l => BlueprintCatalog.Plain(l.Text).Contains(TimeText, StringComparison.Ordinal)).OrderBy(l => l.Left).ToList();
        // A time that belongs to no TIME REMAINING: one of those was missed, and its materials would pass for another job's.
        if (lines.Count(l => Time(l.Text) is not null && clocks.Any(c => OnRow(l, c))) > clocks.Count) return null;
        if (Station(lines, heading) is not { } station) return null;
        // Where the next panel begins: one that is finished has RESULTS there, and the last one can be cut off by the edge.
        var ends = lines.Where(l => BlueprintCatalog.Plain(l.Text) is var text && (text.StartsWith("TIMERE", StringComparison.Ordinal) || text == "RESULTS"))
            .Select(l => l.Left).Order().ToList();
        var jobs = new List<RefineryJobReading>();
        foreach (var clock in clocks)
        {
            var start = clock.Left - 2 * clock.Height;
            var end = ends.Where(e => e > clock.Right).Select(e => e - 2 * clock.Height).FirstOrDefault(double.MaxValue);
            // It can be read in pieces: "1h" and "19m".
            var time = Time(clock.Text) ?? Time(string.Join(' ', lines.Where(l => OnRow(l, clock) && l.Left >= clock.Left && l.Left < end && l.Text.Any(char.IsAsciiDigit))
                .OrderBy(l => l.Left).Select(l => l.Text)));
            if (time is not { } left) return null;
            var panel = lines.Where(l => l.Middle < clock.Middle && l.Middle > heading.Bottom && l.Left >= start && l.Left < end).ToList();
            // Two ores side by side are in two panels: all of the next one's TIME REMAINING was missed.
            var ores = panel.Where(l => Ore(l) is not null).ToList();
            if (ores.Any(a => ores.Any(b => a != b && OnRow(a, b)))) return null;
            jobs.Add(new(Materials(panel), left));
        }
        return jobs.Count == 0 ? null : new(station, jobs);
    }

    private static bool OnRow(ScreenLine a, ScreenLine b) => Math.Abs(a.Middle - b.Middle) < Math.Max(a.Height, b.Height) / 2;

    private static string? Station(IReadOnlyList<ScreenLine> lines, ScreenLine heading)
    {
        // Read as one line with the heading, or as one of its own before it.
        var own = HeadingEnd().Replace(heading.Text, "");
        var text = own != heading.Text && own.Any(char.IsLetter) ? own
            : string.Join(' ', lines.Where(l => OnRow(l, heading) && l.Right <= heading.Left + heading.Height).OrderBy(l => l.Left).Select(l => l.Text));
        var name = text.Trim(' ', '/', '|', '-', ':', '>');
        return name.Length < 3 ? null : CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.ToLowerInvariant());
    }

    private static string? Ore(ScreenLine line)
        => ScSignatures.Ores.Select(o => o.Ore).FirstOrDefault(o => line.Text.Contains(o, StringComparison.OrdinalIgnoreCase));

    /// <summary>The ores named in a panel, each with what it yields. The same ore has a row for every quality of it.</summary>
    private static string Materials(List<ScreenLine> panel)
    {
        var found = new List<(string Ore, int? Yield)>();
        foreach (var line in panel.OrderBy(l => l.Middle))
        {
            if (Ore(line) is not { } ore) continue;
            // Quality, yield, to do, done. With one of them missed there is no telling which is which.
            var numbers = panel.Where(l => l != line && OnRow(l, line) && l.Left > line.Left && Whole().IsMatch(l.Text)).OrderBy(l => l.Left).ToList();
            found.Add((ore, numbers.Count == 4 ? int.Parse(numbers[1].Text.Replace(",", ""), CultureInfo.InvariantCulture) : null));
        }
        return string.Join(", ", found.GroupBy(f => f.Ore)
            .Select(g => g.All(f => f.Yield is not null) ? $"{g.Key} {g.Sum(f => f.Yield!.Value).ToString("N0", CultureInfo.InvariantCulture)} cSCU" : g.Key));
    }

    /// <summary>
    /// "14h 53m", "41m 35s", "1d 2h", also behind TIME REMAINING; null when there is no such time or part of it was misread. One
    /// unit alone is part of a time: "19m" can be what was read of "1h 19m".
    /// </summary>
    internal static TimeSpan? Time(string text)
    {
        var m = Duration().Match(text);
        if (!m.Success) return null;
        var units = Enumerable.Range(1, 4).Where(i => m.Groups[i].Success).ToList();
        if (units.Count < 2 || units[^1] - units[0] >= units.Count || (units[0] == 1 && Part(2) > 23) || Part(3) > 59 || Part(4) > 59) return null;
        var time = new TimeSpan(Part(1), Part(2), Part(3), Part(4));
        return time > TimeSpan.Zero && time < TimeSpan.FromDays(14) ? time : null;

        int Part(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
    }

    [GeneratedRegex(@"^(?:.*[a-z]{5}\W*)?(?=\d)(?:(\d{1,2})\s*d\s*)?(?:(\d{1,2})\s*h\s*)?(?:(\d{1,2})\s*m\s*)?(?:(\d{1,2})\s*s)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Duration();

    /// <summary>Up to 999,999; anything longer is misread.</summary>
    [GeneratedRegex(@"^\s*(?:\d{1,3},\d{3}|\d{1,6})\s*$")]
    private static partial Regex Whole();

    [GeneratedRegex(@"\W*REFINEMENT\s*CENT\w*\W*$", RegexOptions.IgnoreCase)]
    private static partial Regex HeadingEnd();
}

/// <summary>Looks for a refinery's terminal, and while it is open, reads the jobs on it.</summary>
public sealed class RefineryPage : ScreenPage<RefineryReading>
{
    /// <inheritdoc />
    internal override bool Look(IScreenReader screen, CancellationToken ct)
    {
        if (screen.Read(RefineryScreen.Heading) is not { } heading || !RefineryScreen.IsOpen(heading)) return Closed();
        if (ct.IsCancellationRequested) return false;
        Note(screen.Read(RefineryScreen.Page) is { } lines ? RefineryScreen.Read(lines) : null, ct);
        return true;
    }

    /// <summary>The clocks run on between two looks.</summary>
    private protected override bool Same(RefineryReading a, RefineryReading b)
        => a.Station == b.Station && a.Jobs.Count == b.Jobs.Count
            && a.Jobs.Zip(b.Jobs).All(j => j.First.Materials == j.Second.Materials && (j.First.Left - j.Second.Left).Duration() < TimeSpan.FromSeconds(90));
}
