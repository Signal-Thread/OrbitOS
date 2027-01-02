using SignalThread.Orbit.GameLog;

namespace SignalThread.Orbit.GameLog.Tests;

public class GameLogLineTests
{
    [Fact]
    public void Splits_timestamp_level_tag_and_body()
    {
        var l = GameLogLine.Parse("<2026-12-01T20:00:30.000Z> [Notice] <Join PU> address[1] shard[pub_x] [Team]");
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 20, 0, 30, TimeSpan.Zero), l.Timestamp);
        Assert.Equal("Notice", l.Level);
        Assert.Equal("Join PU", l.Tag);
        Assert.StartsWith("address[1]", l.Body);
    }

    [Theory]
    [InlineData("")]
    [InlineData("garbage")]
    [InlineData("<not a date> [Notice] <x>")]
    [InlineData("<2026-12-01T20:00:30.000Z>")]
    public void Never_throws_on_odd_input(string raw)
    {
        var l = GameLogLine.Parse(raw);
        Assert.NotNull(l);
        Assert.Empty(new GameLogParser().Feed(raw).OfType<PlayerLoggedIn>());
    }
}

public class GameLogParserTests
{
    [Theory]
    [InlineData("200", "Some_Pilot", "100", "200", "Some_Pilot", "100")]
    [InlineData("0", "Some_Pilot", "100", null, "Some_Pilot", "100")]
    [InlineData("200", "none", "0", "200", null, null)]
    public void Reads_who_destroyed_whose_vehicle(string owner, string killer, string killerId, string? expectedOwner, string? expectedKiller, string? expectedId)
    {
        var line = $"<2026-12-24T20:00:30.000Z> [Notice] <Vehicle Destroyed> Vehicle 'AEGS_Avenger_Titan_11' [11] class 'AEGS_Avenger_Titan' "
            + $"(owner player [{owner}], driver [0]) destroyed: reason [Combat] level [0] -> [2] flags [4066] killer '{killer}' [{killerId}] authority [0] [Team_CGP4][Vehicle]";
        var e = Assert.Single(new GameLogParser().Feed(line).OfType<VehicleDestroyed>());
        Assert.Equal(new VehicleDestroyed(e.Timestamp, "11", expectedOwner, expectedKiller, expectedId), e);
    }

    private static List<GameLogEvent> Fixture() => GameLogTailer.ReadAll(Path.Combine(AppContext.BaseDirectory, "Fixtures", "session.log")).ToList();

    [Fact]
    public void Reads_client_header()
    {
        var ev = Fixture();
        Assert.Single(ev.OfType<LogStarted>());
        Assert.Equal("4.10.193.11644", ev.OfType<GameVersionDetected>().Single().Version);
        Assert.Equal("LIVE", ev.OfType<ChannelDetected>().Single().Channel);
        Assert.All(ev.OfType<PlayerLoggedIn>(), e => Assert.Equal("TestPilot", e.Handle));
        Assert.Equal("pub_euw1b_12660092_100", ev.OfType<JoinedShard>().Single().Shard);
        Assert.Single(ev.OfType<EnteredUniverse>());
        Assert.Single(ev.OfType<PlayerSpawned>());
    }

    [Fact]
    public void Stitches_multi_line_notifications_and_skips_echoes()
    {
        var ev = Fixture();
        var party = ev.OfType<PartyMemberChanged>().ToList();
        Assert.Equal(2, party.Count);
        Assert.True(party[0].Connected);
        Assert.Equal("WingOne", party[0].Member);
        Assert.False(party[1].Connected);

        var funds = ev.OfType<FundsReceived>().Single();
        Assert.Equal("WingOne", funds.From);
        Assert.Equal(50_000, funds.Amount);

        // Echo lines ("   \"Entering Armistice...\" [1]") must not double-count.
        Assert.Equal(2, ev.OfType<ArmisticeChanged>().Count());
        Assert.DoesNotContain(ev.OfType<HudNotification>(), n => n.Text.Contains("Party"));
    }

    [Fact]
    public void Classifies_contracts_with_markup_stripped()
    {
        var ev = Fixture();
        var contracts = ev.OfType<ContractUpdated>().ToList();
        Assert.Equal(ContractChange.Accepted, contracts[0].Change);
        Assert.Equal("Hostile Takeover", contracts[0].Title);
        Assert.Equal("5e3a1c2d-0b7e-4f1a-9c3d-2a6b8e4f1d07", contracts[0].MissionId);
        Assert.Equal(ContractChange.Completed, contracts[1].Change);
        Assert.Equal("Demeco LMG", ev.OfType<BlueprintReceived>().Single().Blueprint);
    }

    [Fact]
    public void Reads_travel_lines()
    {
        var ev = Fixture();
        var qt = ev.OfType<QuantumTargetSelected>().Single();
        Assert.Equal("rs_ext_pyro2_l4", qt.Destination);
        Assert.Equal("DRAK_Cutlass_Black", qt.Ship);
        Assert.Single(ev.OfType<QuantumArrived>());
        var ctrl = ev.OfType<ShipControlChanged>().Single();
        Assert.False(ctrl.Boarded);
        Assert.Equal("RR_P3_LEO", ev.OfType<LocationChanged>().Single().Location);
        Assert.Equal("Rough & Ready", ev.OfType<JurisdictionEntered>().Single().Jurisdiction);
    }

    [Fact]
    public void Keeps_only_the_local_disconnect()
    {
        var ev = Fixture();
        var d = ev.OfType<Disconnected>().Single();
        Assert.Equal("30016", d.Cause);
        Assert.Equal("User closed the application", ev.OfType<GameQuit>().Single().Reason);
    }

    [Fact]
    public void Collapses_repeated_lines_from_the_live_log()
    {
        var p = new GameLogParser();
        var ev = new List<GameLogEvent>();
        ev.AddRange(p.Feed("<2026-12-15T05:51:23.000Z> FileVersion: 4.10.201.48085"));
        ev.AddRange(p.Feed("<2026-12-15T05:51:23.000Z> ProductVersion: 4.10.201.48085"));
        for (var i = 0; i < 6; i++)
            ev.AddRange(p.Feed("<2026-12-15T05:51:41.000Z> [Notice] <Expect Incoming Connection> nickname=\"demortes\" playerGEID=1 [Team_Network]"));
        ev.AddRange(p.Feed("<2026-12-15T05:51:57.000Z> [Notice] <Channel Disconnected> cause=30010 reason=\"Nub destroyed\" frame=1 isRemote=0 [Team_Network]"));
        ev.AddRange(p.Feed("<2026-12-15T05:51:57.000Z> [Notice] <Channel Disconnected> cause=30010 reason=\"Nub destroyed\" frame=1 isRemote=0 [Team_Network]"));
        Assert.Single(ev.OfType<GameVersionDetected>());
        Assert.Single(ev.OfType<PlayerLoggedIn>());
        Assert.Single(ev.OfType<Disconnected>());
    }

    [Fact]
    public void Reads_the_telemetry_service_announcement()
    {
        var p = new GameLogParser();
        var ev = p.Feed("<2026-12-15T05:51:31.006Z>    [sc.game.telemetry.v1.GameTelemetryService]: 127.0.0.1:2942 [Insecure]");
        Assert.Equal("127.0.0.1:2942", Assert.IsType<TelemetryServiceListening>(Assert.Single(ev)).Address);
    }

    // Line format as Star Citizen 5.0 writes it; "Accept"/"Decline" depends on the player's report setting.
    [Theory]
    [InlineData("Homicide", "Decline' to forgive or the crime will be reported", true)]
    [InlineData("Negligent Homicide", "Accept' to report or the crime will be forgiven", true)]
    [InlineData("Grievous Bodily Harm", "Decline' to forgive or the crime will be reported", false)]
    [InlineData("Destruction of Vehicle", "Accept' to report or the crime will be forgiven", false)]
    public void Names_who_committed_a_crime_against_the_player(string crime, string prompt, bool killed)
    {
        var p = new GameLogParser();
        Assert.Empty(p.Feed($"<2026-12-18T22:30:05.874Z> [Notice] <SHUDEvent_OnNotification> Added notification \"Some_Player committed {crime} against you"));
        var ev = p.Feed($"<2026-12-18T22:30:05.874Z> Press '{prompt}: \" [31] to queue. New queue size: 2, MissionId: [00000000-0000-0000-0000-000000000000], ObjectiveId: [] [Team_CoreGameplayFeatures][Missions][Comms]");
        var c = Assert.IsType<CrimeAgainstPlayer>(Assert.Single(ev));
        Assert.Equal("Some_Player", c.Attacker);
        Assert.Equal(crime, c.Crime);
        Assert.Equal(killed, c.IsKilling);
    }

    // The pair Star Citizen 5.0 writes when a ship is destroyed with the player in it.
    [Theory]
    [InlineData("Combat", "Some_Pilot_96", 200000000002, "Some_Pilot_96", true)]
    [InlineData("Collision", "Some_Pilot", 200000000002, "Some_Pilot", true)] // rammed
    [InlineData("Combat", "AIModule_Unmanned_PU_SecurityNetwork_1000000000009", 1000000000009, "AIModule_Unmanned_PU_SecurityNetwork_1000000000009", false)]
    [InlineData("Collision", "BANU_EnergyRepeater_S2_1000000000009", 1000000000009, null, false)] // hit debris
    [InlineData("Collision", "TestPilot", 200000000001, null, false)] // crashed
    [InlineData("Collision", "none", 0, null, false)]
    [InlineData("Combat", "", 200000000002, null, false)]
    [InlineData("Combat", "Some_Pilot_200000000002", 200000000002, "Some_Pilot_200000000002", false)] // a handle that looks like an entity: still named
    [InlineData("SelfDestruct", "DRAK_Cutlass_Black_1000000000001", 1000000000001, null, false)]
    public void Death_in_a_ship_names_who_destroyed_it(string reason, string killer, long killerId, string? expected, bool byPlayer)
    {
        var d = Die(reason, killer, killerId, "DRAK_Cutlass_Black_1000000000001", 1000000000001);
        Assert.Equal(expected, d.Killer);
        Assert.Equal(byPlayer, d.KilledByPlayer);
    }

    [Fact]
    public void Another_ships_destruction_does_not_name_the_killer()
        => Assert.Null(Die("Combat", "Some_Pilot", 200000000002, "MISC_Razor_EX_1000000000005", 1000000000005).Killer);

    [Fact]
    public void One_destruction_line_gives_an_event_and_the_killer_of_the_death_after_it()
    {
        var p = new GameLogParser();
        var e = Destroy(p, "Combat", "Some_Pilot", 200000000002, "DRAK_Cutlass_Black_1000000000001", 1000000000001);
        Assert.Equal(new VehicleDestroyed(e.Timestamp, "1000000000001", "200000000001", "Some_Pilot", "200000000002"), e);
        Assert.Equal("Some_Pilot", Death(p).Killer);
    }

    [Theory]
    [InlineData("(owner player [200000000001], driver [0]) ", "200000000001")]
    [InlineData("(owner player [0], driver [0]) ", null)]
    [InlineData("", null)]
    public void A_destruction_without_an_owner_still_names_the_killer(string owner, string? expectedOwner)
    {
        var p = new GameLogParser();
        var e = Assert.IsType<VehicleDestroyed>(Assert.Single(p.Feed($"<2026-12-27T03:11:37.678Z> [Notice] <Vehicle Destroyed> Vehicle 'DRAK_Cutlass_Black_1000000000001' [1000000000001] class 'X' {owner}destroyed: reason [Combat] level [0] -> [2] flags [4066] killer 'Some_Pilot' [200000000002] authority [0] [Team_CGP4][Vehicle]")));
        Assert.Equal(expectedOwner, e.OwnerId);
        Assert.Equal("Some_Pilot", Death(p).Killer);
    }

    [Fact]
    public void A_destruction_by_nobody_has_no_killer()
    {
        var e = Destroy(new GameLogParser(), "Collision", "none", 0, "DRAK_Cutlass_Black_1000000000001", 1000000000001);
        Assert.Null(e.Killer);
        Assert.Null(e.KillerId);
    }

    [Fact]
    public void Many_other_destructions_do_not_lose_the_killer()
    {
        var p = new GameLogParser();
        for (var i = 0; i < 63; i++) Destroy(p, "Combat", "Someone", 200000000003, "MISC_Razor_EX", 1000000001000 + i);
        Destroy(p, "Combat", "Some_Pilot", 200000000002, "DRAK_Cutlass_Black_1000000000001", 1000000000001);
        for (var i = 0; i < 10; i++) Destroy(p, "Combat", "Someone", 200000000003, "MISC_Razor_EX", 1000000002000 + i);
        Assert.Equal("Some_Pilot", Death(p).Killer);
    }

    private static PlayerDied Die(string reason, string killer, long killerId, string destroyed, long destroyedId)
    {
        var p = new GameLogParser();
        Destroy(p, reason, killer, killerId, destroyed, destroyedId);
        return Death(p);
    }

    private static VehicleDestroyed Destroy(GameLogParser p, string reason, string killer, long killerId, string destroyed, long destroyedId)
        => Assert.IsType<VehicleDestroyed>(Assert.Single(p.Feed($"<2026-12-27T03:11:37.678Z> [Notice] <Vehicle Destroyed> Vehicle '{destroyed}' [{destroyedId}] class 'X' (owner player [200000000001], driver [0]) destroyed: reason [{reason}] level [0] -> [2] flags [4066] killer '{killer}' [{killerId}] authority [0] [Team_CGP4][Vehicle]")));

    private static PlayerDied Death(GameLogParser p)
    {
        return Assert.IsType<PlayerDied>(Assert.Single(p.Feed("<2026-12-27T03:11:37.732Z> [Notice] <[ActorState] Dead> [ACTOR STATE][CSCActorControlStateDead::PrePhysicsUpdate] Actor 'TestPilot' [200000000001] ejected from zone 'DRAK_Cutlass_Black_1000000000001' [1000000000001] to zone 'pyro2' [830000000001] due to previous zone being in a destroyed vehicle with detached interior. [Team_ActorFeatures][Actor]")));
    }

    [Theory]
    [InlineData("Entered Monitored Space", typeof(MonitoredSpaceChanged))]
    [InlineData("Contract Failed: Delivery Run", typeof(ContractUpdated))]
    [InlineData("Severe Injury Detected - Head - Tier 1 Treatment Required", typeof(InjuryDetected))]
    [InlineData("CrimeStat Rating Cleared", typeof(CrimeStatChanged))]
    [InlineData("Hangar Request Completed", typeof(HudNotification))]
    public void Classifies_notification_text(string text, Type expected)
        => Assert.IsType(expected, GameLogParser.Classify(text, DateTimeOffset.UnixEpoch, null));
}

public class StarCitizenSessionTests
{
    private static StarCitizenSession Replay()
    {
        var s = new StarCitizenSession();
        foreach (var e in GameLogTailer.ReadAll(Path.Combine(AppContext.BaseDirectory, "Fixtures", "session.log"))) s.Apply(e);
        return s;
    }

    [Fact]
    public void Builds_session_summary()
    {
        var s = Replay();
        Assert.Equal("TestPilot", s.Handle);
        Assert.Equal("LIVE", s.Channel);
        Assert.False(s.InUniverse); // quit at the end
        Assert.Equal("Rough & Ready", s.Jurisdiction);
        Assert.False(s.InArmistice);
        Assert.Equal(1, s.QuantumJumps);
        Assert.Equal("rs_ext_pyro2_l4", s.Location);
        Assert.Null(s.CurrentShip);
        Assert.Equal("DRAK_Cutlass_Black", s.LastShip);
        Assert.Empty(s.ActiveContracts);
        Assert.Equal(1, s.ContractsCompleted); // HUD + EndMission count once
        Assert.Equal(0, s.ContractsFailed);
        Assert.Equal(50_000, s.FundsReceived);
        Assert.Equal(1325m, s.ShopSpend);
        Assert.Equal(["Trespassing"], s.Crimes);
        Assert.Equal(1, s.CrimeStatDelta);
        Assert.Empty(s.Injuries); // treated by the med bed
        Assert.Equal(1, s.Deaths);
        Assert.Empty(s.Party);
    }

    [Fact]
    public void Tracks_objectives_against_the_active_contract()
    {
        var s = new StarCitizenSession();
        var t = DateTimeOffset.UnixEpoch;
        s.Apply(new ContractUpdated(t, ContractChange.Accepted, "Box Delivery", null));
        s.Apply(new ObjectiveUpdated(t, "Pick up box", false));
        s.Apply(new ObjectiveUpdated(t, "Pick up box", true));
        s.Apply(new ObjectiveUpdated(t, "Drop off box", false));
        var c = s.ActiveContracts["Box Delivery"];
        Assert.Equal([("Pick up box", true), ("Drop off box", false)], c.Objectives);
    }

    [Fact]
    public void Counts_only_the_players_own_deaths()
    {
        var s = new StarCitizenSession();
        var t = DateTimeOffset.UnixEpoch;
        s.Apply(new PlayerLoggedIn(t, "Me"));
        s.Apply(new PlayerDied(t, "SomeoneElse", null));
        s.Apply(new PlayerDied(t, "Me", null));
        Assert.Equal(1, s.Deaths);
    }
}

public class GameLogTailerTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("scgamelog").FullName;
    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void Follows_appends_and_restarts_on_a_new_log()
    {
        var path = Path.Combine(_dir, "Game.log");
        File.WriteAllText(path, "<2026-12-01T20:00:00.000Z> Log started on X\n<2026-12-01T20:00:12.000Z> [Notice] <Legacy login response> User Login Success - Handle[A] - Time[1]\n");
        var t = new GameLogTailer(path);
        Assert.Equal(2, t.Poll().Count);
        Assert.Empty(t.Poll());

        // A half-written line is held until its newline arrives.
        File.AppendAllText(path, "<2026-12-01T20:00:30.000Z> [Notice] <Join PU> shard[pub_a_1_1]");
        Assert.Empty(t.Poll());
        File.AppendAllText(path, " [Team]\n");
        Assert.IsType<JoinedShard>(Assert.Single(t.Poll()));

        // The game rewrites Game.log on launch: shorter file → start over.
        File.WriteAllText(path, "<2026-12-02T20:00:00.000Z> Log started on Y\n");
        var restarted = t.Poll();
        Assert.True(t.SessionRestarted);
        Assert.IsType<LogStarted>(Assert.Single(restarted));
    }

    [Fact]
    public void A_log_that_cannot_be_opened_yields_nothing_and_says_why()
    {
        var path = Path.Combine(_dir, "nope.log");
        var t = new GameLogTailer(path);
        Assert.Empty(t.Poll());
        Assert.IsType<FileNotFoundException>(t.OpenError);

        File.WriteAllText(path, "");
        Assert.Empty(t.Poll());
        Assert.Null(t.OpenError);

        var folder = new GameLogTailer(_dir);
        Assert.Empty(folder.Poll());
        Assert.IsType<UnauthorizedAccessException>(folder.OpenError);
    }

    [Fact]
    public void Finds_install_roots_in_the_launcher_log()
    {
        var roots = GameLogPaths.ParseLauncherLog(
            "[info] Launching Star Citizen LIVE from (D:\\Games\\Roberts Space Industries\\StarCitizen\\LIVE)\n" +
            "{\"libraryFolder\":\"E:\\\\RSI\\\\StarCitizen\"}\n");
        Assert.Contains(@"D:\Games\Roberts Space Industries\StarCitizen", roots);
        Assert.Contains(@"E:\RSI\StarCitizen", roots);
    }

    [Fact]
    public void Folders_listed_with_commas_in_the_launcher_log_are_told_apart()
    {
        var roots = GameLogPaths.ParseLauncherLog(
            """{ "t":"2026-12-22 22:47:29.935", "[main][info] ": "[LauncherSupport::validateNonExistantDirectories] G:\\RSI,G:\\RSI\\StarCitizen,G:\\RSI\\StarCitizen\\LIVE"  },""");
        Assert.Equal([@"G:\RSI\StarCitizen"], roots);
    }
}

public class ScNamesTests
{
    [Theory]
    [InlineData("DRAK_Cutlass_Black", "Drake Cutlass Black")]
    [InlineData("DRAK_Cutlass_Black_850000000001", "Drake Cutlass Black")]
    [InlineData("@vehicle_NameDRAK_Cutlass_Red", "Drake Cutlass Red")]
    [InlineData("ANVL_Arrow", "Anvil Arrow")]
    [InlineData("Unknown_Thing", "Unknown Thing")]
    public void Ship_names(string cls, string expected) => Assert.Equal(expected, ScNames.Ship(cls));

    [Fact]
    public void Shard_region() => Assert.Equal("euw1b", ScNames.ShardRegion("pub_euw1b_12660092_100"));

    [Theory]
    [InlineData("KLWE_LaserRepeater_S3_1007071511588", "Laser Repeater S3 (Klaus & Werner)")]
    [InlineData("GATS_BallisticGatling_S3_1007071511576", "Ballistic Gatling S3 (Gallenson)")]
    [InlineData("ZZZZ_MassDriver_S2", "Mass Driver S2 (ZZZZ)")]
    [InlineData("LaserCannon", "Laser Cannon")]
    [InlineData("", "")]
    public void Weapon_names(string entity, string expected) => Assert.Equal(expected, ScNames.Weapon(entity));

    [Theory]
    [InlineData("DRAK_Cutlass_Seat_Pilot_1007071511551", "Pilot seat")]
    [InlineData("DRAK_Cutlass_Seat_CoPilot_1007071511552", "Co-pilot seat")]
    [InlineData("RSI_Constellation_Seat_Turret_Top_1007071511553", "Top turret")]
    [InlineData("Pilot seat", "Pilot seat")]
    [InlineData("", "")]
    public void Seat_names(string entity, string expected) => Assert.Equal(expected, ScNames.Seat(entity));
}
