using CommunityToolkit.Mvvm.ComponentModel;
using OrbitOS.App.Services;
using OrbitOS.App.Services.Contracts;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

// The tracked contract from telemetry (#377), on top of the Contracts card: giver, current objective, n/m
// objectives and the time left. The details arrive once per revision and are latched by SignalThread.Orbit.Telemetry.
// When all objectives are done the completion is handed to the earnings tracker, and the next contract payout
// is shown against the contract's title.
public sealed partial class StarCitizenViewModel
{
    private string? _trackedKey;
    private ScContractDetails? _trackedDetails;
    private bool _trackedCompletionNoted;
    private string? _payoutTitle;
    private DateTimeOffset _payoutNotedAt;
    private long _contractEarningsSeen;
    private (string Title, long Before)? _shownPayout;

    /// <summary>True while the player tracks a contract.</summary>
    [ObservableProperty] private bool _hasTrackedContract;
    /// <summary>True while the tracked contract's details for its current revision have not arrived.</summary>
    [ObservableProperty] private bool _trackedPending;
    [ObservableProperty] private string _trackedTitle = None;
    [ObservableProperty] private string _trackedGiver = None;
    [ObservableProperty] private string _trackedObjective = None;
    /// <summary>"2 of 5 objectives".</summary>
    [ObservableProperty] private string _trackedProgress = None;
    /// <summary>Objectives completed, 0..100.</summary>
    [ObservableProperty] private double _trackedProgressPercent;
    /// <summary>"12:34 left", "Expired" or "No time limit".</summary>
    [ObservableProperty] private string _trackedTimeLeft = None;
    /// <summary>The last contract payout put down to a tracked contract ("+25,000 aUEC for ..."), or "".</summary>
    [ObservableProperty] private string _lastPayout = "";

    /// <summary>What the contract reader is doing, or "" while it is off.</summary>
    [ObservableProperty] private string _contractReaderStatus = "";
    [ObservableProperty] private bool _canTurnOnContract;
    /// <summary>Why the last choice made about the reader did not fully take; empty when it did.</summary>
    [ObservableProperty] private string _contractReaderProblem = "";

    /// <summary>More than anyone looks through while they have one contract; they are small.</summary>
    private const int MaxContractsRead = 1000;

    /// <summary>The log's line about accepting a contract, and the last look at its offer, need not come in that order.</summary>
    private static readonly TimeSpan AcceptLag = TimeSpan.FromSeconds(10);

    /// <summary>An offer read this long before is the one they were looking at when they accepted it.</summary>
    private static readonly TimeSpan LookingAt = TimeSpan.FromMinutes(2);

    private readonly List<(ContractReading Read, DateTimeOffset At)> _contractsRead = [];

    /// <summary>Keeps what the contracts page said, until OrbitOS closes.</summary>
    internal void NoteContract(ContractReading read)
    {
        _contractsRead.Add((read, Clock()));
        if (_contractsRead.Count > MaxContractsRead) _contractsRead.RemoveAt(0);
    }

    /// <summary>
    /// What was read about a contract the player has: from the page of that contract itself, or else the last offer with its title
    /// before they accepted it, or when that is long ago, the first right after. Many contracts share a title, and pay differently.
    /// </summary>
    private (ContractReading Read, DateTimeOffset At)? ReadOf(ScContract contract, IEnumerable<ScContract> active)
    {
        if (OnSample) return (ScSampleScreen.Contract(contract.Title), Clock());
        var same = _contractsRead.Where(r => ContractScreen.IsSameTitle(r.Read.Title, contract.Title)).ToList();
        var only = active.Count(c => c.Title == contract.Title) == 1;
        var found = same.FindLast(r => only && !r.Read.IsOffer && r.At >= contract.AcceptedAt);
        if (found.Read is null)
        {
            found = same.FindLast(r => r.Read.IsOffer && r.At <= contract.AcceptedAt);
            if ((found.Read is null || contract.AcceptedAt - found.At > LookingAt)
                && same.Find(r => r.Read.IsOffer && r.At > contract.AcceptedAt && r.At <= contract.AcceptedAt + AcceptLag) is { Read: not null } after) found = after;
        }
        return found.Read is null ? null : found;
    }

    /// <summary>The lines about a contract that come from the screen.</summary>
    private IEnumerable<string> ScreenLines(ScContract contract, IEnumerable<ScContract> active, DateTimeOffset now)
    {
        if (ReadOf(contract, active) is not var (read, at)) yield break;
        yield return $"   {read.Reward.ToString("N0", Inv)} aUEC" + (read.Giver.Length > 0 ? $" · {read.Giver}" : "")
            + ((read.IsOffer ? contract.AcceptedAt : at) + read.Left - now is { } left ? left > TimeSpan.Zero ? $" · {Elapsed(left)} left" : " · out of time" : "");
        if (read.DropOffs.Count > 0) yield return $"   Deliver to {string.Join(", ", read.DropOffs)}";
    }

    private void ShowContract(ScTelemetrySnapshot? snap, DateTimeOffset now)
    {
        AttributePayout(now);
        if (snap?.Actor?.TrackedContract is not { } tracked)
        {
            HasTrackedContract = false;
            TrackedPending = false;
            if (snap?.Actor is not null) { _trackedKey = null; _trackedDetails = null; }
            return;
        }
        HasTrackedContract = true;
        TrackedPending = tracked.DetailsPending;
        // While a new revision's details are on their way, keep showing (and counting down) the last ones.
        if ((tracked.Details ?? _trackedDetails) is not { } d)
        {
            TrackedTitle = "Waiting for the contract details…";
            TrackedGiver = TrackedObjective = TrackedProgress = TrackedTimeLeft = None;
            TrackedProgressPercent = 0;
            return;
        }
        _trackedDetails = d;

        var key = d.ContractId ?? d.Title ?? ""; // "" (not null) for an unnamed contract: null means none seen yet
        if (key != _trackedKey)
        {
            _trackedKey = key;
            // A contract tracked with every objective already done is not news.
            _trackedCompletionNoted = d.ObjectivesTotal > 0 && d.ObjectivesCompleted >= d.ObjectivesTotal;
        }
        TrackedTitle = d.Title ?? "Tracked contract";
        TrackedGiver = d.GiverName ?? None;
        TrackedObjective = d.CurrentObjective ?? (d.ObjectivesTotal > 0 && d.ObjectivesCompleted >= d.ObjectivesTotal ? "All objectives complete" : None);
        TrackedProgress = d.ObjectivesTotal > 0 ? $"{d.ObjectivesCompleted} of {d.ObjectivesTotal} objectives" : None;
        TrackedProgressPercent = d.ObjectivesTotal > 0 ? Math.Clamp(100.0 * d.ObjectivesCompleted / d.ObjectivesTotal, 0, 100) : 0;
        TrackedTimeLeft = d.EndsAt is { } end
            ? end <= now ? "Expired" : ScHudFormat.Duration((end - now).TotalSeconds) + " left"
            : "No time limit";

        if (!tracked.DetailsPending && !_trackedCompletionNoted && d.ObjectivesTotal > 0 && d.ObjectivesCompleted >= d.ObjectivesTotal)
        {
            _trackedCompletionNoted = true;
            NoteTrackedCompletion(d, snap.ReceivedAt);
        }
    }

    /// <summary>
    /// The tracked contract's objectives are all done: a timeline entry (one with the log's "Contract completed"),
    /// and a contract cause for the earnings tracker so the reward is credited to contracts.
    /// </summary>
    private void NoteTrackedCompletion(ScContractDetails d, DateTimeOffset at)
    {
        var title = d.Title ?? "Tracked contract";
        var completed = new ContractUpdated(at, ContractChange.Completed, title, d.ContractId);
        var kind = ScTimeline.KindOf(completed)!;
        if (!_timeline.LogReported(kind, at)) _earnings.Apply(completed); // the log line already gave the tracker this cause
        _timeline.AddOnce(kind, at, "Contract completed: " + title, fromTelemetry: true);
        _payoutTitle = title;
        _payoutNotedAt = at;
    }

    /// <summary>When the contracts total rises after a tracked completion, show that payout with the contract's title.</summary>
    private void AttributePayout(DateTimeOffset now)
    {
        var total = _earnings.BySource.TryGetValue(ScEarningsSource.Contracts, out var v) ? v : 0;
        if (total < _contractEarningsSeen && _shownPayout is { } shown)
        {
            // A late log line showed that money was a trade: take the payout back, and wait for the real one unless it is already in.
            LastPayout = "";
            _shownPayout = null;
            _contractEarningsSeen = shown.Before;
            _payoutTitle ??= shown.Title;
        }
        if (total > _contractEarningsSeen && _payoutTitle is { } title && now - _payoutNotedAt <= ScEarningsTracker.ContractWindow)
        {
            LastPayout = $"Last payout: +{(total - _contractEarningsSeen).ToString("N0", Inv)} aUEC for {title}";
            _shownPayout = (title, _contractEarningsSeen);
            _payoutTitle = null;
        }
        _contractEarningsSeen = total;
    }

    private void ResetContract()
    {
        _trackedKey = null;
        _trackedDetails = null;
        _trackedCompletionNoted = false;
        _payoutTitle = null;
        _shownPayout = null;
        _contractEarningsSeen = 0;
        LastPayout = "";
        HasTrackedContract = false;
    }
}
