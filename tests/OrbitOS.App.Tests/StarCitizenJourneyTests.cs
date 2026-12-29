using OrbitOS.App.ViewModels;
using OrbitOS.App.Settings;
using Sc.Game.Telemetry.V1;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;
using Nexus.UI.Dashboard;
using Nexus.Core.Dashboard;

namespace OrbitOS.App.Tests;

/// <summary>
/// The location, contract, pilot and activity cards fed by the official 5.0 telemetry (#376-#379), with the
/// Game.log as fallback. Frames go through the real <see cref="ScTelemetryState"/>, as on a live stream.
/// </summary>
public sealed class StarCitizenJourneyTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 19, 18, 0, 0, TimeSpan.Zero);

    private sealed class Harness : IDisposable
    {
        private readonly ScTelemetryState _state = new();
        private ulong _sequence;

        public Harness(OrbitOSSettings? settings = null)
        {
            Settings = settings ?? new OrbitOSSettings { UseCommunityData = false };
            Vm = new StarCitizenViewModel(() => Settings, onAlert: Alerts.Add) { Clock = () => Now };
        }

        public OrbitOSSettings Settings { get; }
        public StarCitizenViewModel Vm { get; }
        public List<ScAlert> Alerts { get; } = new();
        public DateTimeOffset Now { get; set; } = T0;

        /// <summary>One frame, received now; the dashboard refreshes with it.</summary>
        public ScTelemetrySnapshot Send(ActorState actor, VehicleState? vehicle = null, params GameEvent.Types.GameEventType[] events)
        {
            var frame = new TelemetryStreamResponse
            {
                Header = new FrameHeader { Sequence = ++_sequence, GameTimeUnixMs = Now.ToUnixTimeMilliseconds() },
                Game = new GameFrame { State = GameState.InGame },
                Actor = new ActorFrame { State = actor },
            };
            if (vehicle is not null) frame.Vehicle = new VehicleFrame { State = vehicle };
            if (events.Length > 0)
            {
                frame.Events = new EventsFrame();
                foreach (var e in events) frame.Events.Events.Add(new GameEvent { Type = e });
            }
            var snap = _state.Apply(frame, Now);
            Vm.ShowLiveSnapshot(snap);
            return snap;
        }

        public void Dispose() => Vm.Dispose();
    }

    private static LocationName Name(string id, string display) => new() { Id = id, DisplayName = display };

    private static ActorState OnFoot(string local = "Lorville", string localId = "Stanton1_Lorville", string? jurisdiction = "Hurston",
        bool armistice = false, uint crimeStat = 0, long balance = 10_000, string player = "", ActorContract? contract = null)
    {
        var state = new ActorState
        {
            Locomotion = ActorLocomotionState.OnFoot,
            UecBalance = balance,
            CrimeStat = crimeStat,
            PlayerName = player,
            Location = new ActorLocation
            {
                Hierarchy = { Name("Stanton", "Stanton"), Name("Stanton1", "Hurston"), Name(localId, local) },
                ArmisticeZone = armistice,
            },
        };
        if (jurisdiction is not null) state.Location.Jurisdiction = Name(jurisdiction.Replace(" ", ""), jurisdiction);
        if (contract is not null) state.TrackedContract = contract;
        return state;
    }

    private static ActorState Seated(ActorOperatorMode? mode = null, ActorCrewRole role = ActorCrewRole.Pilot)
    {
        var state = OnFoot();
        state.Locomotion = ActorLocomotionState.Seated;
        state.CrewRole = role;
        if (mode is { } m) state.OperatorMode = m;
        return state;
    }

    private static VehicleState Ship(VehicleQuantumTravel? quantum = null) => new()
    {
        Name = "Cutlass Black",
        ClassName = "DRAK_Cutlass_Black",
        Flight = new VehicleFlight { Instruments = new VehicleFlightInstruments { HydrogenFuel = 1, QuantumFuel = 1 } },
        QuantumTravel = quantum,
    };

    private static int Count(IEnumerable<string> lines, string text) => lines.Count(l => l.Contains(text, StringComparison.Ordinal));

    // --- #376 location, jurisdiction, quantum

    [Fact]
    public void Location_jurisdiction_and_armistice_come_from_telemetry_with_the_log_as_fallback()
    {
        using var h = new Harness();
        h.Vm.ApplyLogEvent(new LocationChanged(T0, "Area18"));
        h.Vm.ApplyLogEvent(new JurisdictionEntered(T0, "ArcCorp"));
        h.Vm.ApplyLogEvent(new MonitoredSpaceChanged(T0, true));

        h.Send(OnFoot(armistice: true));

        Assert.Equal("Stanton › Hurston › Lorville", h.Vm.Location);
        Assert.Equal("Hurston", h.Vm.Jurisdiction);
        Assert.Equal("Armistice · Monitored", h.Vm.Zones); // monitored space only exists in the log
        Assert.True(h.Vm.InArmistice);

        h.Send(OnFoot(jurisdiction: null));
        Assert.Equal("Outside any jurisdiction", h.Vm.Jurisdiction);
        Assert.False(h.Vm.InArmistice);
    }

    [Fact]
    public void A_new_place_and_jurisdiction_go_in_the_timeline_once_whichever_feed_reports_them_first()
    {
        using var h = new Harness();
        h.Send(OnFoot());                                         // the first place is the baseline, not news
        Assert.Equal(0, Count(h.Vm.EventLines, "Arrived at"));

        h.Now = T0.AddMinutes(5);
        h.Send(OnFoot(local: "Everus Harbor", localId: "Stanton1_L1", jurisdiction: "Crusader"));
        h.Vm.ApplyLogEvent(new LocationChanged(h.Now.AddSeconds(3), "HUR_L1_Everus"));
        h.Vm.ApplyLogEvent(new JurisdictionEntered(h.Now.AddSeconds(2), "Crusader Industries"));
        h.Send(OnFoot(local: "Everus Harbor", localId: "Stanton1_L1", jurisdiction: "Crusader"));

        Assert.Equal(1, Count(h.Vm.EventLines, "Arrived at"));
        Assert.Equal(1, Count(h.Vm.EventLines, "Arrived at Everus Harbor"));
        Assert.Equal(1, Count(h.Vm.EventLines, "jurisdiction"));

        // An older log line for a different moment is still kept.
        h.Vm.ApplyLogEvent(new LocationChanged(T0.AddMinutes(-30), "Area18"));
        h.Send(OnFoot(local: "Everus Harbor", localId: "Stanton1_L1", jurisdiction: "Crusader"));
        Assert.Equal(2, Count(h.Vm.EventLines, "Arrived at"));
    }

    [Fact]
    public void Quantum_travel_shows_state_countdown_and_HUD_distance()
    {
        using var h = new Harness();
        var travel = new VehicleQuantumTravel
        {
            State = QuantumTravelState.Traveling, SpoolRatio = 1, CalibrationRatio = 1, Destination = Name("Stanton2", "Crusader"),
            EtaSeconds = 90, RemainingDistanceM = 12_345_000_000,
        };
        var snap = h.Send(Seated(ActorOperatorMode.QuantumNavigation), Ship(travel));

        Assert.True(h.Vm.HasQuantumDrive);
        Assert.Equal("Traveling", h.Vm.QuantumStatus);
        Assert.Equal("Crusader", h.Vm.QuantumTarget);
        Assert.Equal("1:30", h.Vm.QuantumEta);
        Assert.Equal("12.35 Gm", h.Vm.QuantumDistance);
        Assert.Equal("Traveling to Crusader · 1:30 · 12.35 Gm", h.Vm.Quantum);

        h.Now = T0.AddSeconds(30);                                // no new frame: the countdown still ticks
        h.Vm.ShowLiveSnapshot(snap);
        Assert.Equal("1:00", h.Vm.QuantumEta);
        h.Send(Seated(ActorOperatorMode.QuantumNavigation), Ship(travel));
        Assert.Equal("1:30", h.Vm.QuantumEta);                    // a fresh frame brings the game's own ETA

        var aligning = new VehicleQuantumTravel { State = QuantumTravelState.Aligning, SpoolRatio = 0.5f, CalibrationRatio = 0.25f, Destination = Name("Stanton2", "Crusader") };
        h.Send(Seated(ActorOperatorMode.QuantumNavigation), Ship(aligning));
        Assert.True(h.Vm.QuantumAligning);
        Assert.Equal(50, h.Vm.QuantumSpool, 3);
        Assert.Equal(25, h.Vm.QuantumCalibration, 3);
        Assert.Equal("—", h.Vm.QuantumEta);
        Assert.Equal("Aligning to Crusader", h.Vm.Quantum);
    }

    [Fact]
    public void Quantum_arrival_is_called_out_and_logged_once()
    {
        using var h = new Harness();
        var dest = Name("Stanton2", "Crusader");
        h.Send(Seated(), Ship(new VehicleQuantumTravel { State = QuantumTravelState.Traveling, Destination = dest, EtaSeconds = 4, RemainingDistanceM = 1e6 }));
        h.Now = T0.AddSeconds(5);
        h.Send(Seated(), Ship(new VehicleQuantumTravel { State = QuantumTravelState.Cooldown }));
        h.Vm.ApplyLogEvent(new QuantumArrived(h.Now.AddSeconds(1), "DRAK_Cutlass_Black"));
        h.Send(Seated(), Ship(new VehicleQuantumTravel { State = QuantumTravelState.Cooldown }));

        Assert.Equal("Arrived at Crusader", Assert.Single(h.Alerts, a => a.Kind == ScAlertKind.QuantumArrived).Text);
        Assert.Equal(1, Count(h.Vm.EventLines, "Arrived at Crusader"));
        Assert.Equal(0, Count(h.Vm.EventLines, "Quantum arrival"));
    }

    // --- #377 tracked contract

    private static ActorContract Contract(uint revision, uint done = 0, uint total = 3, DateTimeOffset? ends = null, bool details = true)
    {
        var c = new ActorContract { Revision = revision };
        if (!details) return c;
        c.Details = new ContractDetails
        {
            ContractId = "covalex_local",
            Title = "Covalex Local Delivery",
            GiverName = "Covalex Shipping",
            CurrentObjective = done < total ? new ContractObjective { Text = "Deliver 2 packages to Lorville" } : null,
            ObjectivesCompleted = done,
            ObjectivesTotal = total,
        };
        if (ends is { } e) c.Details.EndsAtUnixMs = e.ToUnixTimeMilliseconds();
        return c;
    }

    [Fact]
    public void The_tracked_contract_shows_details_keeps_them_while_a_revision_is_pending_and_clears_when_untracked()
    {
        using var h = new Harness();
        h.Send(OnFoot(contract: Contract(1, done: 1, ends: T0.AddMinutes(10))));

        Assert.True(h.Vm.HasTrackedContract);
        Assert.False(h.Vm.TrackedPending);
        Assert.Equal("Covalex Local Delivery", h.Vm.TrackedTitle);
        Assert.Equal("Covalex Shipping", h.Vm.TrackedGiver);
        Assert.Equal("Deliver 2 packages to Lorville", h.Vm.TrackedObjective);
        Assert.Equal("1 of 3 objectives", h.Vm.TrackedProgress);
        Assert.Equal("10:00 left", h.Vm.TrackedTimeLeft);

        h.Now = T0.AddSeconds(30);
        h.Send(OnFoot(contract: Contract(2, details: false)));    // a new revision, details not here yet
        Assert.True(h.Vm.TrackedPending);
        Assert.Equal("Covalex Local Delivery", h.Vm.TrackedTitle);
        Assert.Equal("9:30 left", h.Vm.TrackedTimeLeft);

        h.Send(OnFoot(contract: Contract(2, done: 2, ends: T0.AddMinutes(10))));   // late details
        Assert.False(h.Vm.TrackedPending);
        Assert.Equal("2 of 3 objectives", h.Vm.TrackedProgress);
        Assert.Contains(h.Alerts, a => a.Kind == ScAlertKind.ContractObjectiveDone && a.Text == "Objective complete, 2 of 3");

        h.Send(OnFoot());                                         // untracked
        Assert.False(h.Vm.HasTrackedContract);
    }

    [Fact]
    public void A_tracked_contract_with_every_objective_done_is_credited_with_the_next_payout()
    {
        using var h = new Harness();
        h.Send(OnFoot(balance: 10_000, contract: Contract(1, done: 2)));
        h.Now = T0.AddSeconds(10);
        h.Send(OnFoot(balance: 10_000, contract: Contract(2, done: 3)));
        h.Vm.ApplyLogEvent(new ContractUpdated(h.Now.AddSeconds(2), ContractChange.Completed, "Covalex Local Delivery", null));
        h.Now = T0.AddSeconds(40);
        h.Send(OnFoot(balance: 35_000));
        h.Send(OnFoot(balance: 35_000));

        Assert.Equal(1, Count(h.Vm.EventLines, "Contract completed: Covalex Local Delivery"));
        Assert.Equal("Last payout: +25,000 aUEC for Covalex Local Delivery", h.Vm.LastPayout);
        Assert.Contains(h.Vm.EarningsLines, l => l.StartsWith("Contracts  +25,000", StringComparison.Ordinal));
    }

    [Fact]
    public void A_late_commodity_sale_corrects_the_last_payout()
    {
        using var h = new Harness();
        h.Send(OnFoot(balance: 10_000, contract: Contract(1, done: 2)));
        h.Now = T0.AddSeconds(10);
        h.Send(OnFoot(balance: 10_000, contract: Contract(2, done: 3)));
        h.Now = T0.AddSeconds(20);
        h.Send(OnFoot(balance: 60_000));
        h.Send(OnFoot(balance: 60_000));
        Assert.StartsWith("Last payout: +50,000", h.Vm.LastPayout);

        h.Vm.ApplyLogEvent(new CommodityTradeRequested(T0.AddSeconds(19), "SCShop_Trdpst", true, 50_000));
        h.Send(OnFoot(balance: 60_000));
        Assert.Equal("", h.Vm.LastPayout);

        h.Now = T0.AddSeconds(22);
        h.Send(OnFoot(balance: 85_000));
        h.Send(OnFoot(balance: 85_000));
        Assert.Equal("Last payout: +25,000 aUEC for Covalex Local Delivery", h.Vm.LastPayout);
    }

    [Fact]
    public void Commodity_trades_have_their_own_earnings_line_and_an_unknown_balance_is_not_earned()
    {
        using var h = new Harness();
        h.Send(OnFoot(balance: 0));                               // not sent yet
        h.Send(OnFoot(balance: 500_000));
        h.Vm.ApplyLogEvent(new CommodityTradeRequested(h.Now.AddSeconds(1), "SCShop_Trdpst", true, 325_315));
        h.Now = T0.AddSeconds(3);
        h.Send(OnFoot(balance: 825_315));
        h.Send(OnFoot(balance: 825_315));

        Assert.Equal("Commodity trading  +325,315", Assert.Single(h.Vm.EarningsLines));
    }

    // --- #378 pilot and law

    [Fact]
    public void Handle_CrimeStat_and_respawns_come_from_telemetry()
    {
        using var h = new Harness();
        h.Vm.ApplyLogEvent(new PlayerLoggedIn(T0, "Log_Name"));

        h.Send(OnFoot(player: ""));
        Assert.Equal("Log_Name", h.Vm.Handle);                    // empty until the server sends it
        h.Send(OnFoot(player: "Telemetry_Name", crimeStat: 2));
        Assert.Equal("Telemetry_Name", h.Vm.Handle);
        Assert.True(h.Vm.HasCrimeStat);
        Assert.Equal("●●○○○", h.Vm.CrimeStatPips);
        Assert.Contains("CrimeStat 0 → 2 · Hurston", Assert.Single(h.Vm.CrimeHistoryLines));
        Assert.Equal("CrimeStat 2", Assert.Single(h.Alerts, a => a.Kind == ScAlertKind.CrimeStatRaised).Text);

        h.Send(OnFoot(player: "Telemetry_Name"), null, GameEvent.Types.GameEventType.ActorDead);
        h.Send(OnFoot(player: "Telemetry_Name"), null, GameEvent.Types.GameEventType.ActorRespawn);
        Assert.Equal("Clean", h.Vm.CrimeStatPips);
        Assert.Equal(2, h.Vm.CrimeHistoryLines.Count);
        Assert.Equal("1 deaths · 1 respawns", h.Vm.Deaths);
    }

    [Fact]
    public void Timeline_names_the_player_who_killed_you()
    {
        using var h = new Harness();
        h.Send(OnFoot()); // the first frame is the baseline
        h.Vm.ApplyLogEvent(new CrimeAgainstPlayer(T0, "Some_Player", "Grievous Bodily Harm"));
        h.Vm.ApplyLogEvent(new CrimeAgainstPlayer(T0.AddSeconds(2), "Some_Player", "Homicide"));
        h.Send(OnFoot());

        Assert.Contains(h.Vm.EventLines, l => l.EndsWith("  Some_Player committed Grievous Bodily Harm against you", StringComparison.Ordinal));
        Assert.Contains(h.Vm.EventLines, l => l.EndsWith("  Killed by Some_Player", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Timeline_shows_a_death_with_a_known_killer_once(bool logFirst)
    {
        using var h = new Harness();
        h.Send(OnFoot()); // the first frame is the baseline
        var death = new PlayerDied(T0.AddSeconds(1), "Me", null) { Killer = "Some_Pilot", KilledByPlayer = true };
        if (logFirst) h.Vm.ApplyLogEvent(death);
        h.Send(OnFoot(), null, GameEvent.Types.GameEventType.ActorDead);
        if (!logFirst) h.Vm.ApplyLogEvent(death);
        h.Send(OnFoot());

        Assert.Equal(1, Count(h.Vm.EventLines, "Killed by Some_Pilot"));
        Assert.Equal(0, Count(h.Vm.EventLines, "Died"));

        h.Now = T0.AddMinutes(5); // a later death is its own entry
        h.Send(OnFoot(), null, GameEvent.Types.GameEventType.ActorDead);
        Assert.Equal(1, Count(h.Vm.EventLines, "Died"));
    }

    [Theory]
    [InlineData("Some_Pilot", true, "Killed by Some_Pilot")]
    [InlineData("AIModule_Unmanned_PU_SecurityNetwork_1000000000009", false, "Killed by AI Module Unmanned PU Security Network")]
    [InlineData(null, false, "Died")]
    public void Timeline_names_what_destroyed_the_ship_you_died_in(string? killer, bool byPlayer, string expected)
    {
        using var h = new Harness();
        h.Vm.ApplyLogEvent(new PlayerDied(T0, "Me", null) { Killer = killer, KilledByPlayer = byPlayer });
        h.Send(OnFoot());
        Assert.Contains(h.Vm.EventLines, l => l.EndsWith("  " + expected, StringComparison.Ordinal));
    }

    // --- #379 activities and tabs

    [Theory]
    [InlineData(null, ActorCrewRole.Pilot, "ship")]
    [InlineData(ActorOperatorMode.Flight, ActorCrewRole.Pilot, "ship")]
    [InlineData(ActorOperatorMode.QuantumNavigation, ActorCrewRole.Pilot, "ship")]
    [InlineData(ActorOperatorMode.Mining, ActorCrewRole.Pilot, "mining")]
    [InlineData(ActorOperatorMode.Salvage, ActorCrewRole.Crew, "salvage")]
    [InlineData(ActorOperatorMode.Scanning, ActorCrewRole.Pilot, "scan")]
    [InlineData(ActorOperatorMode.Combat, ActorCrewRole.Pilot, "combat")]
    [InlineData(ActorOperatorMode.Missile, ActorCrewRole.Pilot, "combat")]
    [InlineData(null, ActorCrewRole.Gunner, "combat")]
    public void The_operator_mode_and_crew_role_tell_the_activity(ActorOperatorMode? mode, ActorCrewRole role, string activity)
    {
        var state = new ScTelemetryState();
        var snap = state.Apply(new TelemetryStreamResponse
        {
            Header = new FrameHeader { Sequence = 1 },
            Actor = new ActorFrame { State = Seated(mode, role) },
            Vehicle = new VehicleFrame { State = Ship() },
        }, T0);
        Assert.Equal(activity, StarCitizenViewModel.ActivityOf(snap));
    }

    [Fact]
    public void On_foot_and_eva_are_the_foot_activity()
    {
        var state = new ScTelemetryState();
        var eva = OnFoot();
        eva.Locomotion = ActorLocomotionState.Eva;
        var snap = state.Apply(new TelemetryStreamResponse { Header = new FrameHeader { Sequence = 1 }, Actor = new ActorFrame { State = eva } }, T0);
        Assert.Equal("foot", StarCitizenViewModel.ActivityOf(snap));
        Assert.Null(StarCitizenViewModel.ActivityOf(ScTelemetrySnapshot.Empty));
    }

    private static bool IsActive(StarCitizenViewModel vm, string id) => vm.WorkspaceTabs.Tabs.Single(t => t.Id == id).IsActive;

    [Fact]
    public void Mining_salvage_and_combat_switch_to_their_tabs()
    {
        using var h = new Harness();
        h.Vm.SelectTabCommand.Execute(StarCitizenViewModel.FlightTab);

        h.Vm.FollowActivity("mining");
        Assert.True(IsActive(h.Vm, StarCitizenViewModel.MiningTab));
        h.Vm.FollowActivity("salvage");
        Assert.True(IsActive(h.Vm, StarCitizenViewModel.SalvageTab));
        h.Vm.FollowActivity("combat");
        Assert.True(IsActive(h.Vm, StarCitizenViewModel.CombatTab));
        h.Vm.FollowActivity("foot");
        Assert.True(IsActive(h.Vm, StarCitizenViewModel.FootTab));
    }

    [Fact]
    public void Combat_falls_back_to_flight_when_the_combat_tab_was_deleted()
    {
        using var h = new Harness();
        Assert.True(h.Vm.WorkspaceTabs.Delete(StarCitizenViewModel.CombatTab));
        h.Vm.SelectTabCommand.Execute(StarCitizenViewModel.FootTab);

        h.Vm.FollowActivity("combat");
        Assert.True(IsActive(h.Vm, StarCitizenViewModel.FlightTab));
    }

    [Fact]
    public void A_tab_named_after_an_activity_is_its_tab()
    {
        using var h = new Harness();
        Assert.True(h.Vm.WorkspaceTabs.Delete(StarCitizenViewModel.CombatTab)); // a layout from before the default tab
        var combat = h.Vm.WorkspaceTabs.Add();
        h.Vm.WorkspaceTabs.Rename(combat.Id, "Combat");
        h.Vm.SelectTabCommand.Execute(StarCitizenViewModel.FlightTab);

        h.Vm.FollowActivity("ship");
        h.Vm.FollowActivity("combat");
        Assert.True(IsActive(h.Vm, combat.Id));
        h.Vm.FollowActivity("ship");                              // the named tab counts as an activity tab
        Assert.True(IsActive(h.Vm, StarCitizenViewModel.FlightTab));
    }

    [Fact]
    public void A_hand_picked_tab_stays_until_the_activity_changes()
    {
        using var h = new Harness();
        h.Vm.SelectTabCommand.Execute(StarCitizenViewModel.FlightTab);
        h.Vm.FollowActivity("ship");
        h.Vm.SelectTabCommand.Execute(StarCitizenViewModel.MiningTab); // by hand, still flying

        h.Vm.FollowActivity("ship");
        Assert.True(IsActive(h.Vm, StarCitizenViewModel.MiningTab));
        h.Vm.FollowActivity("foot");
        Assert.True(IsActive(h.Vm, StarCitizenViewModel.FootTab));
    }

    [Fact]
    public void Settings_turn_activities_off_and_delay_the_switch()
    {
        var settings = new OrbitOSSettings { UseCommunityData = false, TabFollowOff = ["salvage"], TabFollowDelaySeconds = 10 };
        using var h = new Harness(settings);
        h.Vm.SelectTabCommand.Execute(StarCitizenViewModel.FlightTab);

        h.Vm.FollowActivity("mining", T0);
        Assert.True(IsActive(h.Vm, StarCitizenViewModel.FlightTab));
        h.Vm.FollowActivity("ship", T0.AddSeconds(3));            // a short hop does not switch
        h.Vm.FollowActivity("mining", T0.AddSeconds(4));
        h.Vm.FollowActivity("mining", T0.AddSeconds(9));
        Assert.True(IsActive(h.Vm, StarCitizenViewModel.FlightTab));
        h.Vm.FollowActivity("mining", T0.AddSeconds(14));
        Assert.True(IsActive(h.Vm, StarCitizenViewModel.MiningTab));

        h.Vm.FollowActivity("salvage", T0.AddSeconds(20));
        h.Vm.FollowActivity("salvage", T0.AddSeconds(40));
        Assert.True(IsActive(h.Vm, StarCitizenViewModel.MiningTab)); // salvage is off
    }

    [Fact]
    public void Saved_layouts_do_not_get_the_new_mining_and_salvage_tabs()
    {
        var saved = new DashboardSettings
        {
            ActiveWorkspaceId = "mine",
            Workspaces = [new Workspace { Id = "mine", Name = "Mine", Cards = [new CardLayout { Id = "sc.flight" }] }],
        };
        using var h = new Harness(new OrbitOSSettings { UseCommunityData = false, Dashboard = saved });

        Assert.Equal(["mine"], h.Vm.WorkspaceTabs.Tabs.Select(t => t.Id));
    }

    [Fact]
    public void Time_and_balance_are_tagged_by_activity()
    {
        using var h = new Harness();
        h.Send(Seated(ActorOperatorMode.Mining), Ship());
        for (var i = 1; i <= 8; i++)
        {
            h.Now = T0.AddSeconds(15 * i);
            h.Send(Seated(ActorOperatorMode.Mining), Ship());
        }
        h.Now = T0.AddSeconds(130);
        var sold = OnFoot(balance: 60_000);
        h.Send(sold);

        Assert.Contains("Mining  2 min", h.Vm.ActivityEarningsLines);
        Assert.Contains("On foot  0 min  +50,000", h.Vm.ActivityEarningsLines);
    }

    [Fact]
    public void What_telemetry_reported_since_the_log_began_stays_when_that_log_is_read()
    {
        using var h = new Harness();
        h.Send(OnFoot());
        h.Send(OnFoot(), null, GameEvent.Types.GameEventType.ActorDead);
        h.Now = T0.AddMinutes(10);
        h.Send(OnFoot(), null, GameEvent.Types.GameEventType.ActorDead);
        h.Vm.ApplyLogEvent(new LogStarted(T0.AddMinutes(5)));
        h.Send(OnFoot());

        Assert.StartsWith("1 deaths", h.Vm.Deaths, StringComparison.Ordinal);
        Assert.Single(h.Vm.EventLines, l => l.EndsWith("Died", StringComparison.Ordinal));
    }

    private sealed class FakeStream(ScTelemetrySnapshot snapshot) : OrbitOS.App.Services.ITelemetryStream
    {
        public ScTelemetryStatus Status { get; set; } = ScTelemetryStatus.Connected;
        public ScTelemetrySnapshot Snapshot => snapshot;
        public string? LastError => null;
        public Task RunAsync(CancellationToken ct) => Task.CompletedTask;
    }

    [Fact]
    public void Every_tick_shows_how_the_feeds_are()
    {
        var settings = new OrbitOSSettings { UseCommunityData = false, GameLogPath = Path.Combine(Path.GetTempPath(), "no-such-Game.log") };
        using var vm = new StarCitizenViewModel(() => settings);
        var stream = new FakeStream(ScTelemetrySnapshot.Empty);
        vm.Feeds.OpenTelemetry = _ => stream;
        vm.Start();
        vm.Refresh();
        Assert.True(vm.TelemetryLive);
        Assert.Equal("Telemetry: connected, waiting for you to spawn", vm.TelemetryStatus);

        stream.Status = ScTelemetryStatus.NoPassphraseInGame;
        vm.Refresh();
        Assert.False(vm.TelemetryLive);
        Assert.Contains("• " + OrbitOS.App.Resources.StarCitizenStrings.ProblemTelemetryOff, vm.AlertLines);
    }

    private static readonly Guid Gold = Guid.NewGuid();

    private static CommodityTradeRequested Buy(DateTimeOffset at)
        => new(at, "SCShop", false, 500) { ResourceGuid = Gold, Scu = 2, ScuMatchesBoxes = true };

    /// <summary>The trade log is on but has no lists to look anything up in, so every trade waits.</summary>
    private static ScTradeLogEntry Traded(Harness h, DateTimeOffset at)
    {
        h.Settings.UexTradeLog.Enabled = true;
        h.Vm.TradeLog = new ScTradeLogViewModel(() => h.Settings.UexTradeLog, () => throw new InvalidOperationException("No network in tests"),
            () => throw new InvalidOperationException("No network in tests"), () => h.Now);
        h.Vm.ApplyLogEvent(Buy(at));
        return h.Vm.TradeLog.Entries[0];
    }

    [Fact]
    public void A_trade_belongs_to_the_place_telemetry_reported_when_it_was_made()
    {
        using var h = new Harness();
        h.Send(OnFoot("Lorville"));
        h.Now += TimeSpan.FromSeconds(2);
        h.Send(OnFoot("Lorville"));
        h.Now += TimeSpan.FromSeconds(30);
        h.Send(OnFoot("Teasa"));

        var entry = Traded(h, T0.AddSeconds(1));   // the line is read only now

        Assert.True(entry.PlaceIsLive);
        Assert.Equal("Lorville", entry.Place[^1]);
        Assert.False(Traded(h, T0.AddSeconds(15)).PlaceIsLive);
    }

    [Fact]
    public void A_place_from_before_telemetry_dropped_is_not_live()
    {
        using var h = new Harness();
        var last = h.Send(OnFoot("Lorville"));
        h.Vm.NotePlace(ScTelemetryStatus.Connecting, last);
        h.Vm.ShowStatus(new(ScTelemetryStatus.Connecting, last));
        h.Now += TimeSpan.FromSeconds(1);
        // Connected again, but the client still holds the frame from before.
        h.Vm.NotePlace(ScTelemetryStatus.Connected, last);

        Assert.False(Traded(h, h.Now).PlaceIsLive);
    }

    [Fact]
    public void A_purchase_counts_as_bought_once_the_balance_says_so()
    {
        using var h = new Harness();
        h.Send(OnFoot("Lorville", balance: 10_000));
        h.Vm.ApplyLogEvent(Buy(T0));
        Assert.StartsWith("You last asked to buy 2 SCU at Lorville", h.Vm.PurchaseHint(Gold));

        h.Now += TimeSpan.FromSeconds(2);
        h.Send(OnFoot("Lorville", balance: 9_500));
        Assert.StartsWith("You last bought 2 SCU at Lorville", h.Vm.PurchaseHint(Gold));
    }

    [Fact]
    public void Turning_lookups_off_clears_what_they_found_at_once()
    {
        using var h = new Harness(new OrbitOSSettings { UseCommunityData = true });
        h.Vm.CargoGrid.OwnShipFound(StarCitizen.Community.Wiki.ScWikiClient.ParseVehicleResponse("""{"name":"Cutlass Black"}"""));
        Assert.Equal("Cutlass Black", h.Vm.CargoGrid.Ship);

        h.Settings.UseCommunityData = false;
        h.Vm.StopWhatWasTurnedOff();

        Assert.Equal(("", "Online lookups are off in Settings."), (h.Vm.CargoGrid.Ship, h.Vm.CargoGrid.Status));
    }
}
