using System.Text.RegularExpressions;

namespace OrbitOS.App.Services.Blueprints;

/// <summary>
/// The names of all known blueprints, shipped with the app (<c>Assets/blueprint-names.txt</c>, made by
/// <c>tools/update-blueprint-names.py</c>), so that finding one by name sends nothing anywhere.
/// </summary>
public sealed partial class BlueprintCatalog
{
    /// <summary>How many letters of a name another label on the screen may cover.</summary>
    private const int MaxCovered = 3;

    private static readonly Lazy<BlueprintCatalog> Shipped = new(() =>
    {
        using var stream = typeof(BlueprintCatalog).Assembly.GetManifestResourceStream("OrbitOS.App.blueprint-names.txt")
            ?? throw new InvalidOperationException("The blueprint names are missing from the build.");
        using var reader = new StreamReader(stream);
        return new BlueprintCatalog(reader.ReadToEnd().Split('\n'));
    });

    private readonly List<(string Name, string Plain, string Folded)> _entries;

    /// <param name="names">The names; blank ones are skipped.</param>
    public BlueprintCatalog(IEnumerable<string> names)
        => _entries = names.Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(n => (n, Plain(n), Fold(Plain(n)))).ToList();

    /// <summary>The list that ships with this version.</summary>
    public static BlueprintCatalog Default => Shipped.Value;

    /// <summary>Every name, in the order of the list.</summary>
    public IEnumerable<string> Names => _entries.Select(e => e.Name);

    /// <summary>
    /// The blueprint a text read off the screen stands for, or null when none fits or more than one could. Text recognition
    /// mixes up a letter now and then, so a near miss counts, but never one in a number: "(25 cap)" is not "(20 cap)".
    /// </summary>
    /// <param name="read">The text as read.</param>
    /// <param name="cutOff">The end of the name was hidden, so up to three more letters may follow.</param>
    public string? Match(string read, bool cutOff = false)
    {
        var plain = Plain(SizeTag().Replace(read, ""));
        if (plain.Length < 3) return null;
        var folded = Fold(plain);
        if (cutOff) return Only(_entries.Where(e => e.Folded.StartsWith(folded, StringComparison.Ordinal) && e.Folded.Length - folded.Length <= MaxCovered));
        if (Only(_entries.Where(e => e.Plain == plain)) is { } exact) return exact;
        if (Only(_entries.Where(e => e.Folded == folded)) is { } same) return same;

        var allowed = plain.Length < 6 ? 0 : Math.Clamp(plain.Length / 10, 1, 3);
        if (allowed == 0) return null;
        var digits = Digits(plain);
        var near = _entries.Where(e => Math.Abs(e.Folded.Length - folded.Length) <= allowed && Digits(e.Plain) == digits)
            .Select(e => (Entry: e, Distance: Distance(e.Folded, folded))).Where(x => x.Distance <= allowed).ToList();
        return near.Count == 0 ? null : Only(near.Where(x => x.Distance == near.Min(n => n.Distance)).Select(x => x.Entry));
    }

    private static string? Only(IEnumerable<(string Name, string Plain, string Folded)> found)
        => found.Take(2).ToList() is [var one] ? one.Name : null;

    /// <summary>Letters and digits only, in capitals: the fabricator shows names in capitals, and spaces get lost in reading.</summary>
    internal static string Plain(string text) => string.Concat(text.Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant();

    /// <summary>Letters that look like digits become those digits.</summary>
    private static string Fold(string plain) => string.Concat(plain.Select(c => c switch
    {
        'O' => '0', 'I' or 'L' => '1', 'Z' => '2', 'S' => '5', 'B' => '8', _ => c,
    }));

    private static string Digits(string plain) => string.Concat(plain.Where(char.IsAsciiDigit));

    /// <summary>How many letters to add, drop or change to get from one text to the other.</summary>
    internal static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var above = row[j];
                row[j] = Math.Min(Math.Min(above, row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1));
                diagonal = above;
            }
        }
        return row[b.Length];
    }

    /// <summary>The maker, size and grade in front of a ship component's name: "IND/2/B BroadSpec".</summary>
    [GeneratedRegex(@"^\s*\w{2,5}/\w{1,2}/\w\s+")]
    private static partial Regex SizeTag();
}
