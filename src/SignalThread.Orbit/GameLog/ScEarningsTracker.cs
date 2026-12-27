namespace SignalThread.Orbit.GameLog;

/// <summary>Where a change in the aUEC balance is attributed to.</summary>
public enum ScEarningsSource
{
    /// <summary>A contract reward (the balance rose shortly after a contract completed).</summary>
    Contracts,
    /// <summary>Selling items at a shop kiosk.</summary>
    Sales,
    /// <summary>Buying items at a shop kiosk.</summary>
    Purchases,
    /// <summary>aUEC another player sent.</summary>
    PlayerTransfers,
    /// <summary>Anything the log gave no reason for (fines, rentals, insurance claims, refuels...).</summary>
    Other,
    /// <summary>Buying and selling cargo at a commodity terminal, netted: what trading made or lost.</summary>
    Commodities,
}

/// <summary>
/// Session earnings: the live aUEC balance (from telemetry; Game.log no longer writes it) measured against the
/// balance first seen, with each change attributed to the Game.log event just before it. Attribution is a
/// heuristic: a balance change is put down to the most recent unclaimed contract completion, shop result or
/// player transfer of the right sign inside a short window, and to <see cref="ScEarningsSource.Other"/> otherwise.
/// A commodity trade is only ever logged as a request, so it also has to match the change in amount.
/// Not thread-safe; feed it from one thread. A new Game.log (<see cref="LogStarted"/>) starts a new session.
/// </summary>
public sealed class ScEarningsTracker
{
    /// <summary>How long after a contract completes its reward may still land on the balance.</summary>
    public static readonly TimeSpan ContractWindow = TimeSpan.FromMinutes(3);
    /// <summary>How long after a shop result or player transfer its money may still land on the balance.</summary>
    public static readonly TimeSpan TradeWindow = TimeSpan.FromSeconds(60);
    /// <summary>Below this much elapsed time <see cref="PerHour"/> is null: a rate over a minute or two means little.</summary>
    public static readonly TimeSpan MinimumRateSpan = TimeSpan.FromMinutes(5);

    // Expected is the amount the log gave, when a change must match it to be put down to this cause.
    private readonly List<(DateTimeOffset At, ScEarningsSource Source, int Sign, decimal? Expected)> _causes = new();
    private readonly Dictionary<ScEarningsSource, long> _bySource = new();
    // Changes put down to Other that a log line read a moment later may still explain.
    private readonly List<(DateTimeOffset At, long Delta)> _unexplained = new();

    /// <summary>How long a change with no cause yet waits for a late log line before it stays <see cref="ScEarningsSource.Other"/>.</summary>
    public static readonly TimeSpan LateCauseWindow = TimeSpan.FromSeconds(15);

    /// <summary>How far, as a share of the requested total, a commodity trade's balance change may be from it.</summary>
    private const decimal AmountTolerance = 0.02m;

    /// <summary>The balance when this session's tracking began, or null before the first reading.</summary>
    public long? StartBalance { get; private set; }
    /// <summary>The latest balance reading.</summary>
    public long? Balance { get; private set; }
    /// <summary>When the first balance reading arrived.</summary>
    public DateTimeOffset? StartedAt { get; private set; }
    /// <summary>When the latest balance reading arrived.</summary>
    public DateTimeOffset? LastReadingAt { get; private set; }

    /// <summary>Net change since <see cref="StartBalance"/> (0 before any reading).</summary>
    public long Net => Balance is { } b && StartBalance is { } s ? b - s : 0;

    /// <summary>Total earned (positive changes) and spent (negative changes, as a positive number).</summary>
    public long Earned { get; private set; }
    /// <inheritdoc cref="Earned"/>
    public long Spent { get; private set; }

    /// <summary>Net change per source, only for sources that moved the balance.</summary>
    public IReadOnlyDictionary<ScEarningsSource, long> BySource => _bySource;

    /// <summary>Net aUEC per hour since tracking began, or null before <see cref="MinimumRateSpan"/> has passed.</summary>
    public double? PerHour => Elapsed is { } e && e >= MinimumRateSpan ? Net / e.TotalHours : null;

    /// <summary>Per-hour rate of one source, or null as for <see cref="PerHour"/>.</summary>
    public double? PerHourOf(ScEarningsSource source)
        => Elapsed is { } e && e >= MinimumRateSpan ? (_bySource.TryGetValue(source, out var v) ? v : 0) / e.TotalHours : null;

    /// <summary>Time between the first and latest balance readings.</summary>
    public TimeSpan? Elapsed => StartedAt is { } s && LastReadingAt is { } l ? l - s : null;

    /// <summary>Starts over: the next reading becomes the new start balance.</summary>
    public void Reset()
    {
        StartBalance = null; Balance = null; StartedAt = null; LastReadingAt = null;
        Earned = 0; Spent = 0;
        _bySource.Clear();
        _causes.Clear();
        _unexplained.Clear();
    }

    /// <summary>Takes a balance reading. The first one sets the start; later ones are attributed and added up.</summary>
    public void ObserveBalance(long balance, DateTimeOffset at)
    {
        if (Balance is not { } previous)
        {
            StartBalance = Balance = balance;
            StartedAt = LastReadingAt = at;
            return;
        }
        LastReadingAt = at;
        var delta = balance - previous;
        if (delta == 0) return;
        Balance = balance;
        if (delta > 0) Earned += delta; else Spent -= delta;
        var source = Claim(at, delta);
        Add(source, delta);
        if (source == ScEarningsSource.Other)
        {
            _unexplained.Add((at, delta));
            _unexplained.RemoveAll(u => at - u.At > LateCauseWindow);
        }
    }

    private void Add(ScEarningsSource source, long delta)
    {
        var total = (_bySource.TryGetValue(source, out var v) ? v : 0) + delta;
        if (total == 0) _bySource.Remove(source); else _bySource[source] = total;
    }

    /// <summary>Notes the Game.log events that explain balance changes; every other event is ignored.</summary>
    public void Apply(GameLogEvent e)
    {
        switch (e)
        {
            case LogStarted:
                Reset();
                return;
            case ContractUpdated { Change: ContractChange.Completed }:
            case MissionEnded me when me.CompletionType.Equals("Complete", StringComparison.OrdinalIgnoreCase):
                Note(e.Timestamp, ScEarningsSource.Contracts, +1);
                return;
            case ShopResult { Success: true } r:
                if (r.Kind.Equals("Selling", StringComparison.OrdinalIgnoreCase)) Note(e.Timestamp, ScEarningsSource.Sales, +1);
                else Note(e.Timestamp, ScEarningsSource.Purchases, -1);
                return;
            case CommodityTradeRequested c:
                Note(e.Timestamp, ScEarningsSource.Commodities, c.Selling ? +1 : -1, c.Total);
                return;
            case FundsReceived:
                Note(e.Timestamp, ScEarningsSource.PlayerTransfers, +1);
                return;
        }
    }

    private static bool Matches(long delta, int sign, decimal? expected)
        => Math.Sign(delta) == sign && (expected is not { } x || Math.Abs(Math.Abs(delta) - x) <= Math.Max(1, x * AmountTolerance));

    private void Note(DateTimeOffset at, ScEarningsSource source, int sign, decimal? expected = null)
    {
        // The HUD and the server both report one completed contract; keep a single cause for the pair.
        if (source == ScEarningsSource.Contracts && _causes.Any(c => c.Source == source && (at - c.At).Duration() < TimeSpan.FromSeconds(5)))
            return;
        // The balance may already have moved: the telemetry frame often arrives before the log line is read.
        for (var i = _unexplained.Count - 1; i >= 0; i--)
        {
            var (when, delta) = _unexplained[i];
            if (!Matches(delta, sign, expected) || (at - when).Duration() > LateCauseWindow) continue;
            _unexplained.RemoveAt(i);
            Add(ScEarningsSource.Other, -delta);
            Add(source, delta);
            return;
        }
        _causes.Add((at, source, sign, expected));
        if (_causes.Count > 64) _causes.RemoveAt(0);
    }

    // A cause that names the amount is the better explanation, so those are tried first.
    private ScEarningsSource Claim(DateTimeOffset at, long delta)
        => Claim(at, delta, withAmount: true) ?? Claim(at, delta, withAmount: false) ?? ScEarningsSource.Other;

    private ScEarningsSource? Claim(DateTimeOffset at, long delta, bool withAmount)
    {
        for (var i = _causes.Count - 1; i >= 0; i--)
        {
            var (when, source, sign, expected) = _causes[i];
            if (expected is not null != withAmount) continue;
            var window = source == ScEarningsSource.Contracts ? ContractWindow : TradeWindow;
            if (!Matches(delta, sign, expected) || at - when > window || when - at > LateCauseWindow) continue;
            _causes.RemoveAt(i);
            return source;
        }
        return null;
    }
}
