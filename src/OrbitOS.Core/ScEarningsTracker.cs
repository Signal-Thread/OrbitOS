using SignalThread.Orbit.GameLog;

namespace OrbitOS.Core;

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

    private readonly List<Cause> _causes = new();
    private readonly Dictionary<ScEarningsSource, long> _bySource = new();
    // Recent changes that a log line read a moment later may still explain better: those with no cause (Other), and
    // those claimed by a cause that named no amount.
    private readonly List<(DateTimeOffset At, long Delta, Cause? Cause)> _provisional = new();

    /// <summary>How long a change that no cause explains by amount waits for a late log line before its source is final.</summary>
    public static readonly TimeSpan LateCauseWindow = TimeSpan.FromSeconds(15);

    /// <summary>How far, as a share of the requested total, a commodity trade's balance change may be from it.</summary>
    private const decimal AmountTolerance = 0.02m;

    /// <summary>
    /// Raised when the balance changed by about a commodity trade's total, so the trade went through (the log only
    /// says that it was requested). Raised at most once per trade, from inside <see cref="Apply"/> or
    /// <see cref="ObserveBalance"/>.
    /// </summary>
    public event Action<CommodityTradeRequested>? CommodityTradeConfirmed;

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

    /// <summary>Total earned: the sum of the positive changes.</summary>
    public long Earned { get; private set; }
    /// <summary>Total spent: the negative changes, as a positive number.</summary>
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
        _provisional.Clear();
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
        var cause = Claim(at, delta);
        Add(cause?.Source ?? ScEarningsSource.Other, delta);
        _provisional.RemoveAll(p => at - p.At > LateCauseWindow);
        if (cause?.Expected is null) _provisional.Add((at, delta, cause));
        if (cause?.Trade is { } trade) CommodityTradeConfirmed?.Invoke(trade);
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
                Note(e.Timestamp, ScEarningsSource.Commodities, c.Selling ? +1 : -1, c);
                return;
            case FundsReceived:
                Note(e.Timestamp, ScEarningsSource.PlayerTransfers, +1);
                return;
        }
    }

    private void Note(DateTimeOffset at, ScEarningsSource source, int sign, CommodityTradeRequested? trade = null)
    {
        // The HUD and the server both report one completed contract; keep a single cause for the pair.
        if (source == ScEarningsSource.Contracts && _causes.Any(c => c.Source == source && (at - c.At).Duration() < TimeSpan.FromSeconds(5)))
            return;
        Place(new Cause(at, source, sign, trade));
    }

    /// <summary>Puts a cause to a change that already happened (the telemetry frame often beats the log line), or keeps it for one to come.</summary>
    private void Place(Cause cause)
    {
        var i = _provisional.FindLastIndex(p => p.Cause is null && cause.Explains(p.At, p.Delta));
        // A matching amount is better evidence than the sign alone, so it may take over a change claimed that way.
        if (i < 0 && cause.Expected is not null)
            i = _provisional.FindLastIndex(p => p.Cause is not null && cause.Explains(p.At, p.Delta));
        if (i < 0)
        {
            _causes.Add(cause);
            if (_causes.Count > 64) _causes.RemoveAt(0);
            return;
        }
        var (at, delta, displaced) = _provisional[i];
        if (cause.Expected is not null) _provisional.RemoveAt(i);
        else _provisional[i] = (at, delta, cause);
        Add(displaced?.Source ?? ScEarningsSource.Other, -delta);
        Add(cause.Source, delta);
        // The displaced cause has no amount, so it can't displace another: this ends here.
        if (displaced is { } d) Place(d);
        if (cause.Trade is { } trade) CommodityTradeConfirmed?.Invoke(trade);
    }

    /// <summary>Takes the latest cause that explains the change; one that names the amount is the better explanation.</summary>
    private Cause? Claim(DateTimeOffset at, long delta)
    {
        var i = _causes.FindLastIndex(c => c.Expected is not null && c.Explains(at, delta));
        if (i < 0) i = _causes.FindLastIndex(c => c.Expected is null && c.Explains(at, delta));
        if (i < 0) return null;
        var cause = _causes[i];
        _causes.RemoveAt(i);
        return cause;
    }

    /// <summary>Something the log said that may move the balance. <paramref name="Trade"/> is the commodity trade, when it is one.</summary>
    private readonly record struct Cause(DateTimeOffset At, ScEarningsSource Source, int Sign, CommodityTradeRequested? Trade)
    {
        /// <summary>The amount, when the log gave one.</summary>
        public decimal? Expected => Trade?.Total;

        /// <summary>Whether a balance change has the right sign, time and (when known) amount for this cause.</summary>
        public bool Explains(DateTimeOffset changedAt, long delta)
            => Math.Sign(delta) == Sign
               && changedAt - At <= (Source == ScEarningsSource.Contracts ? ContractWindow : TradeWindow)
               && At - changedAt <= LateCauseWindow
               && (Expected is not { } x || Math.Abs(Math.Abs(delta) - x) <= Math.Max(1, x * AmountTolerance));
    }
}
