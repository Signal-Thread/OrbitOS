using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Nexus.Core.Telemetry;
using Nexus.UI.Telemetry;
using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.ViewModels;

/// <summary>
/// EXPERIMENTAL Star Citizen dashboard. While started it follows the game's local gRPC telemetry
/// (ship and character, live) and its Game.log (location, contracts, crime, party), and turns both into
/// display strings: pilot, vitals, flight, earnings, location, contracts, health &amp; crime, party and a
/// merged timeline, plus alerts (spoken through <c>onAlert</c> when the caller wants them).
/// <see cref="Refresh"/> runs on the UI thread from the main window's tick; the telemetry stream and the
/// log tail run off it. In developer mode both feeds are replaced by <see cref="ScSampleFeed"/>.
/// </summary>
public sealed partial class StarCitizenViewModel : ObservableObject, IDisposable
{
    private const string None = "—";
    private const int TimelineShown = 30;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    private readonly Func<OrbitOSSettings> _settings;
    private readonly GameFeeds _feeds;
    private readonly Action<ScAlert>? _onAlert;
    private readonly UsageStats? _usage;
    private StarCitizenSession _session = new();
    private ScEarningsTracker _earnings = null!;   // see NewEarnings
    private readonly ScAlertMonitor _alerts = new();
    private DateTimeOffset? _lastFrameBeforeDrop;   // reconnected, the client still holds this frame until a new one arrives
    private readonly Func<Func<SettingsDraft, SettingsDraft>, bool> _changeSettings;
    private readonly ScTimeline _timeline = new();
    private long _telemetryEventsSeen = -1;
    private readonly List<DateTimeOffset> _telemetryDeaths = [], _telemetryDowns = [];   // when
    private string _contractsKey = "", _timelineKey = "", _alertsKey = "", _earningsKey = "", _partyKey = "";

    /// <summary>Creates the dashboard; nothing runs until <see cref="Start"/>.</summary>
    /// <param name="settings">The Star Citizen settings, read each time they are needed.</param>
    /// <param name="devMode">Whether developer mode is on (sample data instead of the game). Null: never.</param>
    /// <param name="onAlert">Called on the UI thread for each newly raised alert (e.g. to speak it). Optional.</param>
    /// <param name="saveSettings">Persists the settings after the dashboard layout changes. Optional.</param>
    /// <param name="usage">Opt-in usage statistics, for the buttons worth counting; never for anything the game reports. Optional.</param>
    /// <param name="changeSettings">Changes a setting the Settings dialog also has, and saves it; false when that failed. Optional.</param>
    public StarCitizenViewModel(Func<OrbitOSSettings> settings, Func<bool>? devMode = null, Action<ScAlert>? onAlert = null,
        Action? saveSettings = null, UsageStats? usage = null,
        Func<Func<SettingsDraft, SettingsDraft>, bool>? changeSettings = null)
    {
        _changeSettings = changeSettings ?? (_ => false);
        _settings = settings;
        _feeds = new GameFeeds(settings, devMode ?? (() => false));
        _onAlert = onAlert;
        _usage = usage;
        _lookups = new OnlineLookups(() => OnSample || _settings().UseCommunityData ? null : "Online lookups are off in Settings.");
        _lookupsBlocked = _lookups.Blocked;
        TradeLog = new ScTradeLogViewModel(() => _settings().UexTradeLog, () => Community.Uex, () => Community.Wiki, () => Clock());
        NewEarnings();
        InitMaterials();
        InitBlueprints(saveSettings);
        InitCrafting(saveSettings);
        InitCargoGrid();
        InitSpecs();
        InitTradeRoutes(saveSettings);
        InitReputation();
        InitCards(saveSettings);
    }

    /// <summary>The game's two feeds, or the sample one, for as long as the dashboard runs.</summary>
    internal GameFeeds Feeds => _feeds;

    /// <summary>True between <see cref="Start"/> and <see cref="Stop"/>.</summary>
    public bool IsRunning => _feeds.IsRunning;

    /// <summary>Whether the cards show sample data (developer mode); it stays true after a stop, like the cards.</summary>
    private bool OnSample => _feeds.IsSample;

    /// <summary>The log being followed is of a test server (PTU, EPTU, TECH-PREVIEW), where nothing is the player's to keep.</summary>
    private bool OnTestServer => _feeds.LogPath is { } log && Services.Blueprints.SavedLogBlueprints.IsTestChannel(log);

    // --- status
    [ObservableProperty] private string _telemetryStatus = "Telemetry: off";
    [ObservableProperty] private bool _telemetryLive;
    [ObservableProperty] private string _gameLogStatus = "Game.log: off";
    /// <summary>True while the dashboard shows developer-mode sample data.</summary>
    [ObservableProperty] private bool _isSampleData;

    // --- alerts
    [ObservableProperty] private bool _hasAlerts;

    // --- pilot
    [ObservableProperty] private string _handle = None;
    [ObservableProperty] private string _balance = None;
    [ObservableProperty] private string _activity = None;
    [ObservableProperty] private string _seat = None;

    // --- vitals
    [ObservableProperty] private string _health = None;
    [ObservableProperty] private string _oxygen = None;
    [ObservableProperty] private string _hunger = None;
    [ObservableProperty] private string _thirst = None;
    [ObservableProperty] private string _bodyTemperature = None;
    [ObservableProperty] private string _heartRate = None;
    [ObservableProperty] private string _gravity = None;
    [ObservableProperty] private string _outside = None;

    // --- flight
    [ObservableProperty] private bool _hasShip;
    [ObservableProperty] private string _shipName = "Not in a vehicle";
    [ObservableProperty] private string _shipMaker = "";
    [ObservableProperty] private string _shipHealth = None;
    [ObservableProperty] private string _shields = None;
    [ObservableProperty] private string _speed = None;
    [ObservableProperty] private string _altitude = None;
    [ObservableProperty] private string _heading = None;
    [ObservableProperty] private string _hydrogen = None;
    [ObservableProperty] private string _quantumFuel = None;
    [ObservableProperty] private string _flightState = None;
    [ObservableProperty] private string _masterMode = None;
    [ObservableProperty] private string _systems = None;

    // --- earnings
    [ObservableProperty] private string _earningsNet = None;
    [ObservableProperty] private string _earningsRate = None;
    [ObservableProperty] private string _earningsDetail = "Waiting for the first balance from telemetry";

    // --- location
    [ObservableProperty] private string _location = None;
    [ObservableProperty] private string _jurisdiction = None;
    [ObservableProperty] private string _zones = None;
    [ObservableProperty] private string _shard = None;
    [ObservableProperty] private string _quantum = None;

    // --- contracts / health & crime / party
    [ObservableProperty] private string _contractSummary = "No contracts yet";
    [ObservableProperty] private string _crime = None;
    [ObservableProperty] private string _injuries = None;
    [ObservableProperty] private string _deaths = None;
    [ObservableProperty] private string _partySummary = "Solo";
    [ObservableProperty] private string _money = None;

    /// <summary>Alerts that hold right now, most urgent first.</summary>
    public ObservableCollection<string> AlertLines { get; } = new();

    /// <summary>Active contracts, each followed by its objectives ("  ✓ ..." / "  ○ ...").</summary>
    public ObservableCollection<string> ContractLines { get; } = new();

    /// <summary>Per-activity earnings lines ("Contracts  +25,000  (≈ 50,000/h)").</summary>
    public ObservableCollection<string> EarningsLines { get; } = new();

    /// <summary>Party members online (with when they joined), then those who left.</summary>
    public ObservableCollection<string> PartyLines { get; } = new();

    /// <summary>Newest-first timeline merging Game.log and telemetry events.</summary>
    public ObservableCollection<string> EventLines { get; } = new();

    /// <summary>Starts following telemetry and Game.log (or the sample feed in developer mode). Idempotent.</summary>
    public void Start()
    {
        if (IsRunning) return;
        if (_feeds.ModeChanged)
        {
            // Nothing from the sample feed may stay on screen as if it were live, or the other way round.
            ResetState();
            MiningMarket.Clear();
            SalvageMarket.Clear();
        }
        _feeds.Start();
        _lookupsBlocked = _lookups.Blocked;
        _startedAt = Clock();
        Specs.Clear();
        _places.Interrupt();
        IsSampleData = OnSample;
        ShowBlueprints();
        ShowReputation();
        ShowCrafting();
        ShowCargoGrid();
        if (OnSample)
        {
            TelemetryStatus = "Telemetry: developer mode (sample data)";
            GameLogStatus = "Game.log: developer mode (sample data)";
            PlaySample();
            return;
        }
        if (_feeds.LogPath is { } path)
        {
            GameLogStatus = "Game.log: " + path;
            ReadSavedLogs(path, _feeds.Ended);
        }
        else GameLogStatus = "Game.log: not found. Choose the game folder in Settings";
    }

    /// <summary>Connects again, to what the settings say now. Does nothing while stopped or on sample data.</summary>
    internal void Reconnect()
    {
        if (!IsRunning || OnSample) return;
        Stop();
        Start();
    }

    /// <summary>Stops both feeds. The last values stay on screen. Idempotent.</summary>
    public void Stop()
    {
        if (!_feeds.Stop()) return;
        _lookups.CancelAll();
        TradeLog.Stop();
        _savedLogs = null;
        Screen.Stop();
        StopActions();
        TelemetryStatus = "Telemetry: off";
        TelemetryLive = false;
    }

    /// <inheritdoc />
    public void Dispose() => Stop();

    /// <summary>Developer mode: a new random scenario on every card.</summary>
    [RelayCommand]
    private void Shuffle()
    {
        if (_feeds.Sample is not null) PlaySample();
    }

    /// <summary>UI thread: pull new log lines (tailed off-thread) and the latest telemetry snapshot into the bindings.</summary>
    public void Refresh()
    {
        if (!IsRunning) return;
        if (_feeds.ModeChanged || _feeds.GameLogMoved)
        {
            // Another feed: Start drops everything the other one produced. Another Game.log: its beginning does (ApplyLog).
            Stop();
            Start();
        }
        FollowConsent();

        // One reading for the whole tick, so that every card shows the same moment.
        var reading = _feeds.Read();
        var snap = reading?.Snapshot ?? _feeds.Snapshot;
        if (reading is not null)
        {
            NotePlace(reading.Status, reading.Snapshot);
            foreach (var e in reading.LogEvents) ApplyLog(e);
            ShowStatus(reading);
        }
        ShowTelemetry(snap!, live: reading?.Status is null or ScTelemetryStatus.Connected);
        ShowSession();
        ShowCombatAndCommunity(snap);
        ShowJourney(snap);
        ShowShip(snap);
        ShowShipStatus(snap);
        ShowLoadout(snap);
        ShowVitals(snap);
        ShowPerformance(snap);
        ShowActions(snap);
        ShowTradeLog();
        PumpBlueprints();
        PumpScreen(snap);
        foreach (var card in _allCards)
            if (card.IsCollapsed) card.RefreshCollapsedSummary();
    }

    private void ResetState()
    {
        _session = new StarCitizenSession();
        NewEarnings();
        _alerts.Reset();
        _lastFrameBeforeDrop = null;
        _feedProblems = [];
        _timeline.Clear();
        _telemetryEventsSeen = -1;
        _telemetryDeaths.Clear();
        _telemetryDowns.Clear();
        ResetPerformance();
        ResetJourney();
    }

    private void PlaySample()
    {
        if (_feeds.Sample is not { } sample) return;
        ResetState();
        var now = DateTimeOffset.UtcNow;
        var events = sample.Shuffle(now);
        var readings = sample.BalanceReadings(events);
        // Play log events and balance readings in time order, as the two live feeds would deliver them.
        var merged = events.Select(e => (e.Timestamp, (object)e))
            .Concat(readings.Select(r => (r.At, (object)r.Balance)))
            .OrderBy(x => x.Item1);
        foreach (var (at, item) in merged)
        {
            if (item is GameLogEvent e) ApplyLog(e);
            else _earnings.ObserveBalance((long)item, at);
        }
        TradeLog.ShowSample(ScSampleTradeMarket.Terminals, now);
        ShowTelemetry(sample.Snapshot, live: true);
        ShowSession();
    }

    private void ApplyLog(GameLogEvent e)
    {
        if (e is LogStarted)
        {
            _timeline.StartLog(e.Timestamp);
            _telemetryDeaths.RemoveAll(at => at < e.Timestamp);
            _telemetryDowns.RemoveAll(at => at < e.Timestamp);
        }
        _session.Apply(e);
        NoteTrade(e);   // both before the earnings, which may confirm it at once
        NoteMaterial(e);
        _earnings.Apply(e);
        NoteRefinery(e);
        NoteAccepted(e);
        NoteBlueprint(e);
        ReplayOnLog(e);
        _timeline.Add(e);
    }

    internal void ShowStatus(FeedReading reading)
    {
        var (status, snap) = (reading.Status, reading.Snapshot);
        // A stale stream (open, but the game has built no new frame for a few seconds) shows its last values greyed.
        TelemetryLive = status == ScTelemetryStatus.Connected && !snap.IsStale;
        if (status != ScTelemetryStatus.Connected) _lastFrameBeforeDrop = snap.ReceivedAt;
        _feedProblems = FeedProblems(status, reading.HasPassphrase, hasLog: reading.LogExists, logFailing: reading.LogFailing);
        TelemetryStatus = status switch
        {
            ScTelemetryStatus.Connected when snap.Frames == 0 => "Telemetry: connected, waiting for you to spawn",
            ScTelemetryStatus.Connected when !snap.IsStale && snap.Game is { State: ScGameState.Loading } => "Telemetry: live, loading (alerts paused)",
            ScTelemetryStatus.Connected when !snap.IsStale && snap.Game is { State: ScGameState.FrontEnd } => "Telemetry: live, in the main menu (alerts paused)",
            ScTelemetryStatus.Connected when snap.IsStale => "Telemetry: stale, the game has stopped sending new frames (last values shown)",
            ScTelemetryStatus.Connected => $"Telemetry: live ({snap.Frames.ToString("N0", Inv)} frames)" + (snap.Game is { MenuOpen: true } ? ", menu open" : ""),
            ScTelemetryStatus.Connecting => $"Telemetry: waiting for the game on port {reading.Port}",
            ScTelemetryStatus.Unauthenticated when !reading.HasPassphrase && _settings().PassphraseUnreadable =>
                "Telemetry: the game wants its passphrase, and the one you saved can't be read. Open Settings to unlock your keyring",
            ScTelemetryStatus.Unauthenticated when !reading.HasPassphrase =>
                "Telemetry: the game wants its passphrase. Turn on Game Telemetry in the game, or paste the passphrase in Settings",
            ScTelemetryStatus.Unauthenticated => "Telemetry: " + (reading.Error ?? ScTelemetryPassphrase.Hint) + " Paste it in Settings",
            ScTelemetryStatus.NoPassphraseInGame => "Telemetry: " + (reading.Error ?? "the game has no passphrase yet"),
            _ => "Telemetry: off",
        };
    }

    internal void ShowTelemetry(ScTelemetrySnapshot snap, bool live)
    {
        if (OnSample) TelemetryLive = true;

        // Game events (seat changes, downed, death): into the timeline and the death/down counts.
        if (snap.EventCount < _telemetryEventsSeen) _telemetryEventsSeen = 0; // a new connection starts counting again
        if (_telemetryEventsSeen >= 0)
        {
            foreach (var e in snap.EventsSince(_telemetryEventsSeen))
            {
                if (e.Kind == ScTelemetryEventKind.Died) _telemetryDeaths.Add(e.At);
                if (e.Kind == ScTelemetryEventKind.Downed) _telemetryDowns.Add(e.At);
                if (e.Kind != ScTelemetryEventKind.Other) _timeline.Add(e.At, e.Description);
                ReplayOnTelemetry(e);
            }
        }
        _telemetryEventsSeen = snap.EventCount;
        ReplayOnHealth(snap);
        ReplayOnRating(snap);

        if (live && snap.Frames > 0)
        {
            foreach (var alert in _alerts.Update(snap, _session.QuantumDestination))
            {
                _timeline.Add(snap.ReceivedAt, alert);
                try { _onAlert?.Invoke(alert); }
                catch (Exception ex) { Failures.Report("Voice: speak an alert", ex); }
            }
        }
        ShowAlerts(snap);

        if (snap.Actor is { } a)
        {
            // An unknown balance reads as 0; counting it would book the whole wallet as earned under Other.
            if (snap.Frames > 0 && !OnSample && a.KnownBalance is { } known) _earnings.ObserveBalance(known, snap.ReceivedAt);
            Balance = snap.Frames > 0 ? a.Balance.ToString("N0", Inv) + " aUEC" : None;
            Health = Pct(a.Health?.Fraction);
            Oxygen = Pct(a.Oxygen?.Fraction);
            Hunger = Pct(a.Hunger?.Fraction);
            Thirst = Pct(a.Thirst?.Fraction);
            (HealthFraction, OxygenFraction) = (a.Health?.Fraction, a.Oxygen?.Fraction);
            (HungerFraction, ThirstFraction) = (a.Hunger?.Fraction, a.Thirst?.Fraction);
            BodyTemperature = a.BodyTemperature is { Current: not 0 } bt ? $"{bt.Current.ToString("0.0", Inv)} °C" : None;
            HeartRate = a.HeartRate > 0 ? $"{a.HeartRate.ToString("0", Inv)} bpm" : None;
            Gravity = $"{a.Gravity.ToString("0.00", Inv)} g";
            Outside = $"{a.ExternalTemperature.ToString("0", Inv)} °C · {(a.BreathableAtmosphere ? "breathable" : "not breathable")}";
            var where = a.Locomotion.Length > 0 ? a.Locomotion : None;
            Activity = a.CrewRole.Length > 0 ? $"{where}, {a.CrewRole.ToLowerInvariant()}" : where;
            Seat = a.SeatName.Length > 0 ? ScNames.Seat(a.SeatName) : None;
        }

        if (snap.Vehicle is { } v)
        {
            HasShip = true;
            ShipName = v.Name.Length > 0 ? v.Name : ScNames.Ship(v.ClassName);
            ShipMaker = v.Manufacturer.Length > 0 ? $"{v.Manufacturer} · {v.Type}" : v.Type;
            ShipHealth = Pct(v.Health);
            Shields = v.Shields is { } s ? Pct(s) : None;
            (HullFraction, ShieldFraction) = (v.Health, v.Shields);
            (HydrogenFraction, QuantumFuelFraction) = (v.HydrogenFuel, v.QuantumFuel);
            Speed = $"{v.Speed.ToString("N0", Inv)} m/s";
            Altitude = v.IsLanded ? "Landed" : v.Altitude is { } alt ? Distance(alt) : "In space";
            Heading = $"{((v.Heading % 360 + 360) % 360).ToString("000", Inv)}°";
            Hydrogen = Pct(v.HydrogenFuel);
            QuantumFuel = Pct(v.QuantumFuel);
            var lights = v.LightsOn ? ", lights on" : "";
            FlightState = (v.IsLanded ? "Landed" : v.Gear is { Length: > 0 } g ? $"Flying, gear {g.ToLowerInvariant()}" : "Flying") + lights;
            MasterMode = v.MasterMode is null ? None : v.MasterModeSpooled == true ? $"{v.MasterMode} (quantum spooled)" : v.MasterMode;
            Systems = v.PowerGroups is { } pg
                ? pg.Off() is { Count: > 0 } off ? "Off: " + string.Join(", ", off) : "All power groups on"
                : v.Powered == false ? "Powered down" : None;
        }
        else if (snap.Frames > 0)
        {
            HasShip = false;
            ShipName = "Not in a vehicle";
            ShipMaker = _session.LastShip is { } last ? "Last flown: " + ScNames.Ship(last) : "";
        }
    }

    private void ShowAlerts(ScTelemetrySnapshot snap)
    {
        // The monitor holds its alerts while there is nothing to judge them by (the game closed or stalled, no
        // new frame since reconnecting, a loading screen, the main menu). They may be long over by then, so nothing
        // stays lit; they return if they still hold.
        IReadOnlyList<ScAlert> active = TelemetryLive && snap.ReceivedAt != _lastFrameBeforeDrop
            && snap.Game?.IsLoadingOrMenu != true ? _alerts.Active : [];
        var lines = active.OrderByDescending(x => x.Critical).Select(x => (x.Critical ? "⚠ " : "• ") + x.Text)
            .Concat(_feedProblems.Select(x => "• " + x)).ToList();
        HasAlerts = lines.Count > 0;
        SyncLines(AlertLines, lines, ref _alertsKey);
        LightFrames(active, ScShields.MayBeOff(snap.Vehicle));
    }

    internal void ShowSession()
    {
        var s = _session;
        if (s.Handle is { } h) Handle = h;
        Location = s.Location is null ? None : ScNames.Location(s.Location);
        Jurisdiction = s.Jurisdiction ?? None;
        var zones = new List<string>();
        if (s.InArmistice == true) zones.Add("Armistice");
        if (s.InMonitoredSpace is { } m) zones.Add(m ? "Monitored" : "Unmonitored");
        if (s.OnPrivateProperty == true) zones.Add("Private property");
        Zones = zones.Count == 0 ? None : string.Join(" · ", zones);
        Shard = s.Shard is null ? None : $"{ScNames.ShardRegion(s.Shard)} · {s.GameVersion ?? "?"} {s.Channel}".Trim();
        Quantum = s.QuantumDestination is { } dest ? $"Heading to {ScNames.Location(dest)}" : $"{s.QuantumJumps} jumps this session";
        if (_feeds is { Sample: null, LiveSnapshot: null or { Vehicle: null } } && s.CurrentShip is { } piloting)
        {
            // No telemetry: the log still knows which ship the player is flying.
            HasShip = true;
            ShipName = ScNames.Ship(piloting);
        }

        var now = Clock();
        ContractSummary = $"{s.ActiveContracts.Count} active · {s.ContractsCompleted} done · {s.ContractsFailed} failed";
        var lines = new List<string>();
        foreach (var c in s.ActiveContracts.Values.OrderBy(c => c.AcceptedAt))
        {
            lines.Add($"{c.Title}  ({Elapsed(now - c.AcceptedAt)})");
            lines.AddRange(ScreenLines(c, s.ActiveContracts.Values, now));
            lines.AddRange(c.Objectives.Select(o => (o.Done ? "   ✓ " : "   ○ ") + o.Objective));
        }
        SyncLines(ContractLines, lines, ref _contractsKey);

        Crime = s.Crimes.Count == 0 && s.CrimeStatDelta == 0 ? "Clean" :
            $"{string.Join(", ", s.Crimes.Distinct())} (CrimeStat {s.CrimeStatDelta.ToString("+0;-0;0", Inv)})".TrimStart(' ');
        Injuries = s.Injuries.Count == 0 ? "None" : string.Join(", ", s.Injuries.Select(kv => $"{kv.Key} {kv.Value}"));
        var deaths = Math.Max(s.Deaths, _telemetryDeaths.Count);
        var parts = new List<string> { $"{deaths} deaths" };
        if (_telemetryDowns.Count > 0) parts.Add($"{_telemetryDowns.Count} downed");
        Deaths = string.Join(" · ", parts);
        Money = $"+{s.FundsReceived.ToString("N0", Inv)} received · −{s.ShopSpend.ToString("N0", Inv)} shops";

        PartySummary = ScDiscordPresenceMapper.PartyText(s) ?? "Solo";
        var party = s.Party.OrderBy(p => p, StringComparer.OrdinalIgnoreCase)
            .Select(p => s.PartyJoinedAt.TryGetValue(p, out var at) ? $"● {p}  (since {at.ToLocalTime().ToString("HH:mm", Inv)})" : "● " + p)
            .Concat(s.PartyOthers > s.Party.Count ? [$"● {s.PartyOthers - s.Party.Count} not named in the log yet"] : [])
            .Concat(s.PartyLeftAt.OrderByDescending(kv => kv.Value).Select(kv => $"○ {kv.Key}  (left {kv.Value.ToLocalTime().ToString("HH:mm", Inv)})"))
            .ToList();
        SyncLines(PartyLines, party, ref _partyKey);

        ShowEarnings();

        var feed = _timeline.Newest(TimelineShown)
            .Select(x => $"{x.At.ToLocalTime().ToString("HH:mm", Inv)}  {x.Text}").ToList();
        SyncLines(EventLines, feed, ref _timelineKey);
    }

    private void ShowEarnings()
    {
        var e = _earnings;
        if (e.StartBalance is null)
        {
            EarningsNet = None;
            EarningsRate = None;
            EarningsDetail = !IsRunning ? "Needs telemetry (the log has no balance)" : "Waiting for the first balance from telemetry";
            SyncLines(EarningsLines, [], ref _earningsKey);
            return;
        }
        EarningsNet = Signed(e.Net) + " aUEC";
        EarningsRate = e.PerHour is { } ph ? $"{Signed((long)Math.Round(ph))} aUEC/h" : "rate after 5 min";
        EarningsDetail = $"Since {e.StartedAt!.Value.ToLocalTime().ToString("HH:mm", Inv)} ({Elapsed(e.Elapsed ?? TimeSpan.Zero)}) · " +
                         $"earned {e.Earned.ToString("N0", Inv)}, spent {e.Spent.ToString("N0", Inv)}";
        var lines = e.BySource.OrderByDescending(kv => kv.Value)
            .Select(kv => $"{SourceName(kv.Key)}  {Signed(kv.Value)}" +
                          (e.PerHourOf(kv.Key) is { } r ? $"  (≈ {Signed((long)Math.Round(r))}/h)" : ""))
            .ToList();
        SyncLines(EarningsLines, lines, ref _earningsKey);
    }

    private static string SourceName(ScEarningsSource s) => s switch
    {
        ScEarningsSource.Contracts => "Contracts",
        ScEarningsSource.Sales => "Sales",
        ScEarningsSource.Purchases => "Purchases",
        ScEarningsSource.PlayerTransfers => "From players",
        ScEarningsSource.Commodities => "Commodity trading",
        _ => "Other",
    };

    private static void SyncLines(ObservableCollection<string> target, List<string> lines, ref string key)
    {
        var k = string.Join('\n', lines);
        if (k == key) return;
        key = k;
        target.Clear();
        foreach (var l in lines) target.Add(l);
    }

    private static string Elapsed(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1
            ? $"{((int)t.TotalHours).ToString(Inv)} h {t.Minutes.ToString("00", Inv)} min"
            : $"{((int)t.TotalMinutes).ToString(Inv)} min";
    }

    private static string Distance(float metres) => metres >= 10_000
        ? $"{(metres / 1000).ToString("N1", Inv)} km"
        : $"{metres.ToString("N0", Inv)} m";

    private static string Signed(long v) => (v >= 0 ? "+" : "−") + Math.Abs(v).ToString("N0", Inv);
    private static string Pct(double? fraction) => fraction is { } f ? $"{(Math.Clamp(f, 0, 1) * 100).ToString("0", Inv)}%" : None;
    private static string Pct(float fraction) => Pct((double)fraction);
}
