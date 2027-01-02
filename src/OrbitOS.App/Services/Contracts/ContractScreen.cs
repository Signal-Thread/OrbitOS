using System.Globalization;
using System.Text.RegularExpressions;
using OrbitOS.App.Services.Blueprints;
using OrbitOS.App.Services.Mining;
using OrbitOS.App.Services.ScreenReading;

namespace OrbitOS.App.Services.Contracts;

/// <summary>What the mobiGlas says about one contract.</summary>
/// <param name="Title">Its title, as the page shows it.</param>
/// <param name="IsOffer">The page offers it, so the player does not have it yet.</param>
/// <param name="Reward">What it pays in aUEC.</param>
/// <param name="Giver">Who it is for; "" when that could not be read.</param>
/// <param name="Left">How long the player has for it once accepted; null when the page names no deadline.</param>
/// <param name="DropOffs">Where its objectives say to deliver to; empty when they name no place.</param>
public sealed record ContractReading(string Title, bool IsOffer, int Reward, string Giver, TimeSpan? Left, IReadOnlyList<string> DropOffs);

/// <summary>
/// The contracts page of the mobiGlas: tabs at the top, a list at the left, and beside it the contract that is selected, with its
/// title, a box with Reward and Contracted By, its text and its objectives.
/// </summary>
public static partial class ContractScreen
{
    /// <summary>Where the page's tabs OFFERS and BEACONS are.</summary>
    public static readonly ScreenArea Tabs = new(-0.30, 0.08, 0.28, 0.13) { FromCentre = true };

    /// <summary>Where the selected contract is, without the list at its left.</summary>
    public static readonly ScreenArea Page = new(-0.30, 0.15, 0.78, 0.83) { FromCentre = true, Detail = 1000 };

    // Sizes on the page in window heights, measured on screenshots of 5.0.
    private const double PageHeight = 0.68, TitleHeight = 0.031, TitleBottom = 0.13, RowGap = 0.012, LineGap = 0.022;

    /// <summary>Whether the page is open.</summary>
    public static bool IsOpen(IReadOnlyList<ScreenLine> tabs) => Find(tabs, "OFFERS") is not null && Find(tabs, "BEACONS") is not null;

    private static ScreenLine? Find(IEnumerable<ScreenLine> lines, string word)
        => lines.Where(l => BlueprintCatalog.Distance(BlueprintCatalog.Plain(l.Text), word) <= 1).Select(l => (ScreenLine?)l).FirstOrDefault();

    /// <summary>What the page says, or null when no contract is selected, or its title or reward is not certain.</summary>
    /// <param name="lines">The lines in <see cref="Page"/>.</param>
    /// <param name="height">The height of the picture they are from.</param>
    public static ContractReading? Read(IReadOnlyList<ScreenLine> lines, int height)
    {
        var unit = height / PageHeight;
        if (Find(lines, "REWARD") is not { } reward || Value(reward) is not { } paid || Amount().Match(paid) is not { Success: true } amount
            || !int.TryParse(amount.Groups[1].Value.Replace(",", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var auec) || auec == 0) return null;

        var title = string.Join(' ', lines.Where(l => l.Height >= TitleHeight * unit && l.Middle < TitleBottom * unit && l.Right < reward.Left)
            .OrderBy(l => l.Middle).Select(l => l.Text.Trim()));
        if (title.Length < 4) return null;

        var giver = Find(lines, "CONTRACTEDBY") is { } by ? Value(by) ?? "" : "";
        var left = Find(lines, "CONTRACTDEADLINE") is { } deadline && Value(deadline) is { } time ? RefineryScreen.Time(time) : null;
        return new(title, Find(lines, "ACCEPTOFFER") is not null, auec, giver, left, DropOffs(lines, unit));

        // All that stands after it in its row: a value can be read in pieces, and a piece of one is another value.
        string? Value(ScreenLine label) => lines.Where(l => l.Left > label.Right && Math.Abs(l.Middle - label.Middle) < RowGap * unit)
            .OrderBy(l => l.Left).Select(l => l.Text.Trim()).ToList() is { Count: > 0 } pieces ? string.Join(' ', pieces) : null;
    }

    /// <summary>The places in "Deliver … to …", each once. An objective can run on over several lines.</summary>
    private static List<string> DropOffs(IReadOnlyList<ScreenLine> lines, double unit)
    {
        if (Find(lines, "PRIMARYOBJECTIVES") is not { } heading) return [];
        var objectives = new List<(string Text, double Middle)>();
        foreach (var line in lines.Where(l => l.Top > heading.Bottom && l.Right > heading.Left && l.Left > heading.Left - 0.08 * unit && l.Text.Trim().Length > 1).OrderBy(l => l.Middle))
        {
            if (objectives.Count > 0 && !Starts().IsMatch(line.Text) && line.Middle - objectives[^1].Middle < LineGap * unit)
                objectives[^1] = ($"{objectives[^1].Text} {line.Text.Trim()}", line.Middle);
            else objectives.Add((line.Text.Trim(), line.Middle));
        }
        return objectives.Select(o => Delivery().Match(o.Text)).Where(m => m.Success).Select(m => m.Groups[1].Value.TrimEnd('.', ' '))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Whether the two are one title, but for spaces, capitals and punctuation.</summary>
    public static bool IsVeryTitle(string read, string title) => BlueprintCatalog.Plain(read) == BlueprintCatalog.Plain(title);

    /// <summary>Whether the game's log or telemetry means the contract with this title. A letter or two can be misread.</summary>
    public static bool IsSameTitle(string read, string title)
    {
        string a = BlueprintCatalog.Plain(read), b = BlueprintCatalog.Plain(title);
        return a == b || (Math.Min(a.Length, b.Length) >= 12 && BlueprintCatalog.Distance(a, b) <= 1 && Digits(a) == Digits(b));

        static string Digits(string s) => string.Concat(s.Where(char.IsAsciiDigit));
    }

    /// <summary>
    /// "88,000", with at most the currency's sign in front. A letter touching it can be a misread digit: "l5,000". So can a comma:
    /// "881000".
    /// </summary>
    [GeneratedRegex(@"^(?:[^\w\s.,-]\s*|[A-Za-z]\s+)?(\d{1,3}(?:,\d{3})*)$")]
    private static partial Regex Amount();

    [GeneratedRegex(@"^\W*(?:Deliver|Collect|Drop|Pick)\b", RegexOptions.IgnoreCase)]
    private static partial Regex Starts();

    [GeneratedRegex(@"^\W*(?:Deliver|Drop)\b.*?\bto\s+(\w.{2,})$", RegexOptions.IgnoreCase)]
    private static partial Regex Delivery();
}

/// <summary>Looks for the mobiGlas contracts page, and while it is open, reads the contract that is selected.</summary>
public sealed class ContractPage : ScreenPage<ContractReading>
{
    /// <inheritdoc />
    internal override bool Look(IScreenReader screen, CancellationToken ct)
    {
        if (screen.Read(ContractScreen.Tabs) is not { } tabs || !ContractScreen.IsOpen(tabs)) return Closed();
        if (ct.IsCancellationRequested) return false;
        ContractReading? reading = null;
        screen.Read(ContractScreen.Page, (picture, lines) => reading = ContractScreen.Read(lines, picture.Height));
        Note(reading, ct);
        return true;
    }

    /// <summary>The time left runs on between two looks, but not by much.</summary>
    private protected override bool Same(ContractReading a, ContractReading b)
        => (a.Title, a.IsOffer, a.Reward, a.Giver) == (b.Title, b.IsOffer, b.Reward, b.Giver) && a.DropOffs.SequenceEqual(b.DropOffs)
            && (a.Left is null) == (b.Left is null) && !((a.Left - b.Left)?.Duration() > TimeSpan.FromSeconds(90));
}
