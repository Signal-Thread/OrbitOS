using System.Globalization;
using System.Text.RegularExpressions;
using OrbitOS.App.Services.Blueprints;
using OrbitOS.App.Services.ScreenReading;

namespace OrbitOS.App.Services.Mining;

/// <summary>A refinery job that is running.</summary>
/// <param name="Materials">What it makes, with the amount where that could be read: "Gold 1,200"; "" when none could.</param>
/// <param name="Left">How long it still takes.</param>
public sealed record RefineryJobReading(string Materials, TimeSpan Left);

/// <summary>What a refinery's terminal says.</summary>
public sealed record RefineryReading(string Station, IReadOnlyList<RefineryJobReading> Jobs);

/// <summary>
/// The refinery's terminal: REFINEMENT CENTER with the station's name to its left, and a panel for each job, side by side,
/// with its materials and below them TIME REMAINING.
/// </summary>
public static partial class RefineryScreen
{
    /// <summary>Where the heading is.</summary>
    public static readonly ScreenArea Heading = new(0, 0, 1, 0.35);

    /// <summary>The whole terminal.</summary>
    public static readonly ScreenArea Page = new(0, 0, 1, 1) { Detail = 1600 };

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
        // A time that belongs to no TIME REMAINING: one of those was missed, and its job would pass for one that is gone.
        if (lines.Count(l => Time(l.Text) is not null && clocks.Any(c => OnRow(l, c))) > clocks.Count) return null;
        if (Station(lines, heading) is not { } station) return null;   // whose jobs they are decides which ones they replace
        var jobs = new List<RefineryJobReading>();
        for (var i = 0; i < clocks.Count; i++)
        {
            var clock = clocks[i];
            var end = i + 1 < clocks.Count ? clocks[i + 1].Left : double.MaxValue;
            var time = Time(clock.Text) ?? lines.Where(l => OnRow(l, clock) && l.Left >= clock.Left && l.Left < end).OrderBy(l => l.Left)
                .Select(l => Time(l.Text)).FirstOrDefault(t => t is not null);
            if (time is not { } left) return null;   // a job with no time would pass for one that is gone
            var start = clock.Left - 2 * clock.Height;
            jobs.Add(new(Materials(lines.Where(l => l.Middle < clock.Middle && l.Middle > heading.Bottom && l.Left >= start && l.Left < end - 2 * clock.Height).ToList()), left));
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

    /// <summary>The ores named in a panel, each with the whole number behind it.</summary>
    private static string Materials(List<ScreenLine> panel)
    {
        var found = new List<string>();
        foreach (var line in panel.OrderBy(l => l.Middle))
        {
            if (ScSignatures.Ores.Select(o => o.Ore).FirstOrDefault(o => line.Text.Contains(o, StringComparison.OrdinalIgnoreCase)) is not { } ore
                || found.Any(f => f.StartsWith(ore, StringComparison.Ordinal))) continue;
            var amount = panel.Where(l => l != line && OnRow(l, line) && l.Left > line.Left).OrderBy(l => l.Left).Select(l => l.Text).Prepend(line.Text)
                .Select(t => Amount().Match(t)).FirstOrDefault(m => m.Success)?.Groups[1].Value.Replace(",", "");
            found.Add(int.TryParse(amount, NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? $"{ore} {n.ToString("N0", CultureInfo.InvariantCulture)}" : ore);
        }
        return string.Join(", ", found);
    }

    /// <summary>"14h 53m", "41m 35s", "1d 2h"; null when there is no such time.</summary>
    internal static TimeSpan? Time(string text)
    {
        var m = Duration().Match(text);
        if (!m.Success) return null;
        var time = new TimeSpan(Part(1), Part(2), Part(3), Part(4));
        return time > TimeSpan.Zero && time < TimeSpan.FromDays(14) ? time : null;

        int Part(int i) => m.Groups[i].Success ? int.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 0;
    }

    [GeneratedRegex(@"(?<!\w)(?=\d)(?:(\d{1,2})\s*d\s*)?(?:(\d{1,2})\s*h\s*)?(?:(\d{1,2})\s*m\s*)?(?:(\d{1,2})\s*s)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Duration();

    [GeneratedRegex(@"(?<![\d.,])(\d{1,3}(?:,\d{3})+|\d+)(?:\s*c?SCU)?\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex Amount();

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
