using System.Globalization;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Services;

/// <summary>
/// What happened this session, in one list. Game.log and telemetry both report some moments (an arrival, a death), at
/// slightly different times and in their own words; the timeline keeps one entry for each. UI thread only.
/// </summary>
internal sealed class ScTimeline
{
    private const int Limit = 200;
    private const string DiedText = "Died"; // also ScTelemetryEvent.Description
    private const string KilledByPrefix = "Killed by ";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Two feeds reporting the same kind of change this close together are one change.</summary>
    private static readonly TimeSpan SameChange = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan SameEntry = TimeSpan.FromSeconds(15);

    private readonly List<(DateTimeOffset At, string Text)> _entries = [];   // oldest first
    private readonly List<(DateTimeOffset At, string Kind, bool FromTelemetry)> _kinds = [];

    /// <summary>The latest entries, newest first.</summary>
    public IEnumerable<(DateTimeOffset At, string Text)> Newest(int count) => _entries.AsEnumerable().Reverse().Take(count);

    /// <summary>Another session: nothing of the one before counts.</summary>
    public void Clear()
    {
        _entries.Clear();
        _kinds.Clear();
    }

    /// <summary>
    /// The game started a new log at this time, which is read from its beginning. What was before it goes; what
    /// telemetry reported since then stays, because the log may be read long after it was started.
    /// </summary>
    public void StartLog(DateTimeOffset at)
    {
        _entries.RemoveAll(x => x.At < at);
        _kinds.RemoveAll(k => k.At < at);
    }

    /// <summary>Adds what a Game.log event says, if it says something worth an entry.</summary>
    public void Add(GameLogEvent e)
    {
        if (Describe(e) is { } text) AddOnce(KindOf(e), e.Timestamp, text, fromTelemetry: false);
    }

    /// <summary>
    /// Adds a raised alert: the journey notices read as plain events (and stand in for the log's version of the same
    /// moment); everything else is marked as a warning.
    /// </summary>
    public void Add(DateTimeOffset at, ScAlert alert)
    {
        var kind = alert.Kind switch
        {
            ScAlertKind.ArmisticeEntered or ScAlertKind.ArmisticeLeft => "armistice",
            ScAlertKind.CrimeStatRaised or ScAlertKind.CrimeStatCleared => "crimestat",
            ScAlertKind.QuantumArrived => "arrived",
            _ => null,
        };
        AddOnce(kind, at, kind is null ? "⚠ " + alert.Text : alert.Text, fromTelemetry: true);
    }

    /// <summary>
    /// Adds an entry unless the other feed already reported the same kind of change (an arrival, a jurisdiction,
    /// armistice, CrimeStat, a completed contract) within <see cref="SameChange"/>; the wording of the two feeds
    /// differs, so the text alone cannot tell. A null kind is always added.
    /// </summary>
    public void AddOnce(string? kind, DateTimeOffset at, string text, bool fromTelemetry)
    {
        if (kind is not null)
        {
            if (Reported(kind, at, !fromTelemetry)) return;
            _kinds.Add((at, kind, fromTelemetry));
            if (_kinds.Count > Limit) _kinds.RemoveAt(0);
        }
        Add(at, text);
    }

    /// <summary>Whether Game.log reported this kind of change around this time.</summary>
    public bool LogReported(string kind, DateTimeOffset at) => Reported(kind, at, byTelemetry: false);

    private bool Reported(string kind, DateTimeOffset at, bool byTelemetry)
        => _kinds.Any(k => k.Kind == kind && k.FromTelemetry == byTelemetry && (k.At - at).Duration() < SameChange);

    /// <summary>Adds an entry, unless it is there already.</summary>
    public void Add(DateTimeOffset at, string text)
    {
        // Telemetry and the log can both report one moment (a death, a seat change): keep the first.
        bool SameMoment((DateTimeOffset At, string Text) x) => (x.At - at).Duration() < SameEntry;
        if (_entries.Any(x => x.Text == text && SameMoment(x))) return;
        // A death with a known killer stands in for the plain one, whichever arrives first.
        if (text == DiedText && _entries.Any(x => x.Text.StartsWith(KilledByPrefix, StringComparison.Ordinal) && SameMoment(x))) return;
        if (text.StartsWith(KilledByPrefix, StringComparison.Ordinal)) _entries.RemoveAll(x => x.Text == DiedText && SameMoment(x));
        var i = _entries.Count;
        while (i > 0 && _entries[i - 1].At > at) i--;
        _entries.Insert(i, (at, text));
        if (_entries.Count > Limit) _entries.RemoveRange(0, _entries.Count - Limit);
    }

    /// <summary>The kind of change a Game.log event reports, for <see cref="AddOnce"/>; null for the rest.</summary>
    public static string? KindOf(GameLogEvent e) => e switch
    {
        LocationChanged => "location",
        JurisdictionEntered => "jurisdiction",
        ArmisticeChanged => "armistice",
        CrimeStatChanged => "crimestat",
        QuantumArrived => "arrived",
        ContractUpdated { Change: ContractChange.Completed } c => "contract-completed:" + c.Title,
        _ => null,
    };

    internal static string? Describe(GameLogEvent e) => e switch
    {
        LocationChanged l => "Arrived at " + ScNames.Location(l.Location),
        JurisdictionEntered j => "Entered " + j.Jurisdiction + " jurisdiction",
        ArmisticeChanged a => a.Inside ? "Entered armistice zone" : "Left armistice zone",
        QuantumTargetSelected q => "Quantum target " + ScNames.Location(q.Destination),
        QuantumArrived => "Quantum arrival",
        ShipControlChanged c => (c.Boarded ? "Took the controls of " : "Left the pilot seat of ") + ScNames.Ship(c.Ship),
        ContractUpdated c => $"Contract {c.Change.ToString().ToLowerInvariant()}: {c.Title}",
        ObjectiveUpdated o => (o.Completed ? "Objective done: " : "New objective: ") + o.Objective,
        BlueprintReceived b => "Blueprint: " + b.Blueprint,
        FundsReceived f => $"{f.From} sent {f.Amount.ToString("N0", Inv)} aUEC",
        ShopResult { Success: true } r => $"{r.Kind} at {r.Shop}",
        CrimeCommitted c => "Crime: " + c.Crime,
        CrimeAgainstPlayer { IsKilling: true } c => KilledByPrefix + c.Attacker,
        CrimeAgainstPlayer c => $"{c.Attacker} committed {c.Crime} against you",
        CrimeStatChanged cs => cs.Direction switch { > 0 => "CrimeStat increased", < 0 => "CrimeStat decreased", _ => "CrimeStat cleared" },
        InjuryDetected i => $"{i.Severity} injury: {i.BodyPart}",
        MedBedHealed => "Treated in a med bed",
        PlayerDied { Killer: { } killer } d => KilledByPrefix + (d.KilledByPlayer ? killer : ScNames.Weapon(killer)),
        PlayerDied => DiedText,
        PlayerSpawned => "Spawned",
        PartyMemberChanged p => $"{p.Member} {(p.Connected ? "joined" : "left")} the party",
        PartyChanged p => p.Change switch
        {
            PartyChange.Created => "Created a party",
            PartyChange.Joined => "Joined a party",
            PartyChange.Left => "Left the party",
            _ => "Party disbanded",
        },
        PartyInviteReceived p => p.From + " invited you to a party",
        JoinedShard s => "Joined shard " + ScNames.ShardRegion(s.Shard),
        EnteredUniverse => "Entered the universe",
        Disconnected d => "Disconnected: " + d.Reason,
        GameQuit => "Game closed",
        // Game.log: "Medical Bed: The bed has restored your health and reset your BDL. Use the Treatment tab..." (injuries stay).
        HudNotification n when n.Text.StartsWith("Medical Bed:", StringComparison.Ordinal) && n.Text.Contains("restored your health", StringComparison.Ordinal)
            => "Medical bed restored your health",
        HudNotification n => n.Text.Replace('\n', ' '),
        _ => null,
    };
}
