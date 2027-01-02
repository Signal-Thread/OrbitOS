using System.Globalization;
using System.Text.RegularExpressions;
using OrbitOS.App.Services.ScreenReading;

namespace OrbitOS.App.Services.Mining;

/// <summary>A signature read off the scanner.</summary>
public sealed record RockReading(int Signature);

/// <summary>
/// Reads the signature the scanner shows near the middle of the view. There is no heading to look for, so it looks only
/// while the telemetry says the player is scanning or mining, and only a number that some ore explains counts.
/// </summary>
public sealed partial class SignaturePage : ScreenPage<RockReading>
{
    /// <summary>Where the number is, just above the middle. It moves with the player's head, and is tiny: about 12 pixels high at 1080p.</summary>
    public static readonly ScreenArea Area = new(-0.35, 0.27, 0.35, 0.47) { FromCentre = true, Detail = 1500 };

    private volatile bool _scanning;

    /// <summary>The player is scanning or mining.</summary>
    public bool Scanning { get => _scanning; set => _scanning = value; }

    /// <inheritdoc />
    internal override bool Look(IScreenReader screen, CancellationToken ct)
    {
        if (!_scanning || screen.Read(Area) is not { } lines) return Closed();
        // Looking around, the number comes and goes: seeing none doesn't make the same one news again.
        if (Signature(lines) is { } signature) Note(new(signature), ct);
        return true;
    }

    /// <summary>The one number that can be a signature, or null when there is none or more than one.</summary>
    internal static int? Signature(IReadOnlyList<ScreenLine> lines)
        => lines.Select(l => Number().Match(l.Text)).Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[1].Value + m.Groups[2].Value, CultureInfo.InvariantCulture))
            .Where(n => ScSignatures.Rocks(n).Count > 0).Distinct().Take(2).ToList() is [var one] ? one : null;

    /// <summary>"3,170", with nothing behind: "3,170 m" is a distance. The icon in front can be read as one sign, or as a digit: "2 3,170".</summary>
    [GeneratedRegex(@"^\s*(?:[^\d\s.,+-]\s*|\d\s+)?(\d{1,3})[.,:/]{0,2}\s?(\d{3})\s*$")]
    private static partial Regex Number();
}
