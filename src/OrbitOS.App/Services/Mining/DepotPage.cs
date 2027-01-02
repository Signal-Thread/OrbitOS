using System.Globalization;
using System.Text.RegularExpressions;
using OrbitOS.App.Services.ScreenReading;

namespace OrbitOS.App.Services.Mining;

/// <summary>How full the ship's salvage depot is, in whole SCU.</summary>
public sealed record DepotReading(int Filled, int Capacity)
{
    /// <summary>Nothing more goes in.</summary>
    public bool IsFull => Filled >= Capacity;
}

/// <summary>
/// Reads "DEPOT 4.2/13.0 SCU" off the salvage HUD. Where that is differs by ship and moves with the player's head, so it
/// looks at much of the view, and only while the telemetry says the player is salvaging.
/// </summary>
public sealed partial class DepotPage : ScreenPage<DepotReading>
{
    /// <summary>Right of the middle and below it.</summary>
    public static readonly ScreenArea Area = new(0.15, 0.40, 0.90, 0.80) { FromCentre = true };

    private volatile bool _salvaging;

    /// <summary>The player is salvaging.</summary>
    public bool Salvaging { get => _salvaging; set => _salvaging = value; }

    /// <inheritdoc />
    internal override bool Look(IScreenReader screen, CancellationToken ct)
    {
        if (!_salvaging || screen.Read(Area) is not { } lines) return Closed();
        // Looking around, it comes and goes: that doesn't make the same amount news again.
        if (Depot(lines) is { } depot) Note(depot, ct);
        return true;
    }

    /// <summary>The amount on the same row as the word DEPOT, or null when it is not there or makes no sense.</summary>
    internal static DepotReading? Depot(IReadOnlyList<ScreenLine> lines)
    {
        if (lines.Where(l => l.Text.TrimStart().StartsWith("DEPOT", StringComparison.OrdinalIgnoreCase)).ToList() is not [var label, ..]) return null;
        var amount = lines.Where(l => l.Left >= label.Left && Math.Abs(l.Middle - label.Middle) < label.Height)
            .Select(l => Amount().Match(l.Text)).FirstOrDefault(m => m.Success);
        if (amount is null) return null;
        var filled = decimal.Parse(amount.Groups[1].Value, CultureInfo.InvariantCulture);
        var capacity = decimal.Parse(amount.Groups[2].Value, CultureInfo.InvariantCulture);
        // Whole SCU: it fills all the time, and the same has to be read twice. Only a full one counts as full.
        return capacity < 1 || filled > capacity ? null : new((int)(filled == capacity ? Math.Ceiling(filled) : filled), (int)Math.Ceiling(capacity));
    }

    /// <summary>"0.0/13.0 SCU". The decimal is required: without its point, 4.2 would be 42.</summary>
    [GeneratedRegex(@"(?<![\d.,])(\d{1,4}\.\d)\s*/\s*(\d{1,4}\.\d)\s*SCU", RegexOptions.IgnoreCase)]
    private static partial Regex Amount();
}
