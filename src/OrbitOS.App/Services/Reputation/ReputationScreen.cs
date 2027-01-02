using System.Globalization;
using System.Text.RegularExpressions;
using OrbitOS.App.Services.Blueprints;
using OrbitOS.App.Services.ScreenReading;
using SkiaSharp;

namespace OrbitOS.App.Services.Reputation;

/// <summary>Where the player stands on one ladder of a faction.</summary>
/// <param name="Section">The ladder's heading on the page, e.g. "Bounty Hunting".</param>
/// <param name="Rank">The rank they have.</param>
/// <param name="Progress">How far through that rank they are, 0 to 1.</param>
/// <param name="Next">The rank after it; null at the top.</param>
/// <param name="RankAt">The points the rank starts at, when the ladder is known.</param>
/// <param name="NextAt">The points the next one starts at, when the ladder is known.</param>
public sealed record ReputationStanding(string Section, string Rank, double Progress, string? Next, int? RankAt, int? NextAt);

/// <summary>What the page says about one faction.</summary>
public sealed record ReputationReading(string Faction, IReadOnlyList<ReputationStanding> Standings);

/// <summary>
/// The reputation page of the mobiGlas. It shows one faction: its name, then for each ladder a heading and a card for every
/// rank, four in a row from the lowest to the highest. Which rank the player has is only in the colours: the bar above
/// each rank's name is green as far as they have got.
/// </summary>
public static partial class ReputationScreen
{
    /// <summary>Where the page's tabs CAREER and DOSSIER are.</summary>
    public static readonly ScreenArea Tabs = new(-0.25, 0.07, 0.06, 0.13) { FromCentre = true };

    /// <summary>Where the faction is, with its ladders.</summary>
    public static readonly ScreenArea Page = new(-0.25, 0.15, 0.66, 0.80) { FromCentre = true, Detail = 1300 };

    // Sizes on the page in window heights, measured on screenshots of 5.0.
    private const double PageHeight = 0.65, FactionHeight = 0.033, WordGap = 0.014, LineGap = 0.025, ColumnDrift = 0.014,
        RowGap = 0.05, BarWidth = 0.1215, BarAbove = 0.026, BarBelow = 0.009, TitleLeft = 0.05, TitleRow = 0.02, TitleAboveMin = 0.14, TitleAboveMax = 0.20;

    private const string NotEligible = "NOTELIGIBLE";

    /// <summary>Whether the page is open.</summary>
    public static bool IsOpen(IReadOnlyList<ScreenLine> tabs) => Has(tabs, "CAREER") && Has(tabs, "DOSSIER");

    private static bool Has(IReadOnlyList<ScreenLine> lines, string word)
        => lines.Any(l => BlueprintCatalog.Plain(l.Text) is var text && (text.Contains(word, StringComparison.Ordinal) || BlueprintCatalog.Distance(text, word) <= 1));

    /// <summary>
    /// What the page says, or null when nothing on it is certain. A ladder is left out when part of it is scrolled away or
    /// its bars make no sense.
    /// </summary>
    public static ReputationReading? Read(SKBitmap picture, IReadOnlyList<ScreenLine> lines, ReputationLadders ladders)
    {
        var unit = picture.Height / PageHeight;
        var texts = Join(lines, unit);
        if (texts.Find(t => t.Height >= FactionHeight * unit) is not { Text.Length: > 1 } faction) return null;

        var name = ladders.Faction(faction.Text) ?? Name(faction.Text);
        var standings = new List<ReputationStanding>();
        var titles = texts.Where(t => t.Top > faction.Bottom && IsTitle(t, texts, unit)).ToList();
        for (var i = 0; i < titles.Count; i++)
        {
            var end = i + 1 < titles.Count ? titles[i + 1].Top : double.MaxValue;
            var cards = Cards(texts.Where(t => t.Top > titles[i].Bottom && t.Middle < end && !titles.Contains(t)), unit);
            if (Standing(Section(titles[i].Text, name), cards, picture, unit, ladders) is { } standing) standings.Add(standing);
        }
        return standings.Count == 0 ? null : new(name, standings);
    }

    /// <summary>A ladder's heading stands alone at the left, with the emblems of the first rank between it and that rank's name.</summary>
    private static bool IsTitle(ScreenLine text, List<ScreenLine> all, double unit)
    {
        if (text.Left > TitleLeft * unit || all.Any(t => t != text && Math.Abs(t.Middle - text.Middle) < TitleRow * unit)) return false;
        var below = all.Where(t => t.Middle > text.Middle && t.Left < (TitleLeft + ColumnDrift) * unit).Select(t => t.Middle - text.Middle).DefaultIfEmpty().Min();
        return below > TitleAboveMin * unit && below < TitleAboveMax * unit;
    }

    /// <summary>The words of one line of text can come apart: put back together, from top to bottom.</summary>
    private static List<ScreenLine> Join(IReadOnlyList<ScreenLine> lines, double unit)
    {
        var joined = new List<ScreenLine>();
        foreach (var word in lines.OrderBy(l => l.Left))
        {
            // A single letter is part of an emblem, unless it is the number of a rank: "RANK I".
            var text = word.Text.Trim();
            if (text.Length < 2 && text is not ("I" or "V" or "X")) continue;
            var i = joined.FindIndex(l => Math.Abs(l.Middle - word.Middle) < Math.Min(l.Height, word.Height) / 3 && word.Left - l.Right < WordGap * unit);
            if (i < 0)
            {
                if (text.Length > 1) joined.Add(word);
            }
            else
            {
                var l = joined[i];
                joined[i] = new($"{l.Text} {word.Text}", l.Left, Math.Min(l.Top, word.Top), word.Right, Math.Max(l.Bottom, word.Bottom));
            }
        }
        return [.. joined.OrderBy(l => l.Middle)];
    }

    /// <summary>The lines of each rank's card, in reading order.</summary>
    private static List<List<ScreenLine>> Cards(IEnumerable<ScreenLine> lines, double unit)
    {
        var cards = new List<List<ScreenLine>>();
        foreach (var line in lines)
        {
            var card = cards.Find(c => Math.Abs(c[0].Left - line.Left) < ColumnDrift * unit && line.Middle - c[^1].Middle < LineGap * unit);
            if (card is null) cards.Add([line]);
            else card.Add(line);
        }
        var rows = new List<List<List<ScreenLine>>>();
        foreach (var card in cards)
        {
            if (rows.Count > 0 && card[0].Middle - rows[^1][0][0].Middle < RowGap * unit) rows[^1].Add(card);
            else rows.Add([card]);
        }
        return rows.SelectMany(r => r.OrderBy(c => c[0].Left)).ToList();
    }

    private static ReputationStanding? Standing(string section, List<List<ScreenLine>> cards, SKBitmap picture, double unit, ReputationLadders ladders)
    {
        var ladder = ladders.Ladder(cards.Select(c => (IReadOnlyList<string>)Enumerable.Range(1, c.Count).Select(n => string.Join(' ', c.Take(n).Select(l => l.Text))).ToList()).ToList());
        var ranks = cards.Select((c, i) => (Name: ladder?[i].Name ?? Label(c, picture), From: ladder?[i].From, Lit: Lit(picture, c[0], unit)))
            .Where(r => BlueprintCatalog.Plain(r.Name) != NotEligible).ToList();   // stays dark even for those far above it

        var at = ranks.FindLastIndex(r => r.Lit > 0.02);
        if (at < 0 || ranks.Take(at).Any(r => r.Lit < 0.9)) return null;
        // With the last one lit, more may follow that were not read. Only a known ladder says that it is the highest.
        if (at == ranks.Count - 1 && ladder is null) return null;
        var next = at + 1 < ranks.Count ? ranks[at + 1] : default;
        return new(section, ranks[at].Name, ranks[at].Lit > 0.96 ? 1 : ranks[at].Lit, next.Name, ranks[at].From, next.From);
    }

    /// <summary>A rank's name when its ladder is not known: the white lines. What the rank unlocks follows in light blue.</summary>
    private static string Label(List<ScreenLine> card, SKBitmap picture)
        => Name(string.Join(' ', card.Take(1).Concat(card.Skip(1).TakeWhile(l => !IsBlue(picture, l))).Select(l => l.Text)));

    private static bool IsBlue(SKBitmap picture, ScreenLine line)
    {
        int bright = 0, blue = 0;
        for (var y = Math.Max(0, (int)line.Top); y < Math.Min(picture.Height, line.Bottom); y++)
            for (var x = Math.Max(0, (int)line.Left); x < Math.Min(picture.Width, line.Right); x++)
                if (picture.GetPixel(x, y) is { Green: > 170 } c)
                {
                    bright++;
                    blue += c.Blue - c.Red;
                }
        return blue > 20 * bright;
    }

    /// <summary>How much of the bar above a rank's name is green, 0 to 1.</summary>
    private static double Lit(SKBitmap picture, ScreenLine label, double unit)
    {
        int left = Math.Max(0, (int)(label.Left - 0.004 * unit)), right = Math.Min(picture.Width, (int)(label.Left + (BarWidth + 0.011) * unit));
        int top = Math.Max(0, (int)(label.Middle - BarAbove * unit)), bottom = Math.Max(0, (int)(label.Middle - BarBelow * unit));
        var most = 0;
        for (var y = top; y < bottom; y++)
        {
            var green = 0;
            for (var x = left; x < right; x++)
                if (IsGreen(picture.GetPixel(x, y))) green++;
            most = Math.Max(most, green);
        }
        return Math.Min(1, most / (BarWidth * unit));
    }

    /// <summary>The bar's green, and not the blue grey of the part still to go, nor a light that shines through the page.</summary>
    private static bool IsGreen(SKColor c) => c.Green > 150 && c.Green - c.Blue > 15 && c.Green - c.Red > 20;

    /// <summary>A ladder's heading, without the faction's own name that some keys end with.</summary>
    private static string Section(string capitals, string faction)
    {
        var name = Name(capitals).Replace("Shipcombat", "Ship Combat", StringComparison.Ordinal);
        return name.Length > faction.Length && name.EndsWith(faction, StringComparison.OrdinalIgnoreCase) ? name[..^faction.Length].TrimEnd() : name;
    }

    /// <summary>The page is in capitals. A name the game has no text for shows its key: "@RepScope_ShipCombat_HeadHunters_Name".</summary>
    private static string Name(string capitals)
    {
        var text = Key().Match(capitals) is { Success: true } key ? key.Groups[1].Value.Replace('_', ' ') : capitals;
        return Roman().Replace(CultureInfo.InvariantCulture.TextInfo.ToTitleCase(text.Trim().ToLowerInvariant()), m => m.Value.ToUpperInvariant());
    }

    [GeneratedRegex(@"^@?REP_?SCOPE[_ ](.+?)[_ ]NAME$", RegexOptions.IgnoreCase)]
    private static partial Regex Key();

    [GeneratedRegex(@"\b(?:I{2,3}|IV|VI{1,3}|IX)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Roman();
}

/// <summary>Looks for the mobiGlas reputation page, and while it is open, reads the faction on it. Only the ranks are kept.</summary>
public sealed class ReputationPage(ReputationLadders ladders) : ScreenPage<ReputationReading>
{
    /// <inheritdoc />
    internal override bool Look(IScreenReader screen, CancellationToken ct)
    {
        if (screen.Read(ReputationScreen.Tabs) is not { } tabs || !ReputationScreen.IsOpen(tabs)) return Closed();
        if (ct.IsCancellationRequested) return false;
        ReputationReading? reading = null;
        screen.Read(ReputationScreen.Page, (picture, lines) => reading = ReputationScreen.Read(picture, lines, ladders));
        Note(reading, ct);
        return true;
    }

    /// <summary>The page moves a little, so a bar can come out a pixel longer.</summary>
    private protected override bool Same(ReputationReading a, ReputationReading b)
        => a.Faction == b.Faction && a.Standings.Count == b.Standings.Count
            && a.Standings.Zip(b.Standings).All(s => Math.Abs(s.First.Progress - s.Second.Progress) < 0.02 && s.First with { Progress = 0 } == s.Second with { Progress = 0 });
}
