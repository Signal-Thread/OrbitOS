using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Tests;

/// <summary>The Star Citizen presence takes location, quantum destination and handle from telemetry first (#376).</summary>
public sealed class ScDiscordPresenceTelemetryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 19, 20, 0, 0, TimeSpan.Zero);
    private static readonly ScPresencePrivacy NoLocation = new(DiscordLocationDetail.Off, ShowHandle: true);

    private static StarCitizenSession Session(params GameLogEvent[] events)
    {
        var s = new StarCitizenSession();
        s.Apply(new LogStarted(T0));
        s.Apply(new PlayerLoggedIn(T0, "Log_Name"));
        s.Apply(new EnteredUniverse(T0));
        foreach (var e in events) s.Apply(e);
        return s;
    }

    private static ScActor Actor() =>
        new ScActor(null, null, null, null, null, 70, 1, "Seated", "Pilot", "", 0, 20, true)
        {
            PlayerName = "Telemetry_Name",
            Location = new ScLocation([new("Stanton", "Stanton"), new("Stanton4", "microTech"), new("NB", "New Babbage")],
                new ScLocationName("microTech", "microTech"), true),
        };

    private static ScVehicle Ship(ScQuantumTravel? qt) =>
        new("Cutlass Black", "DRAK_Cutlass_Black", "Drake", "Ship", 1, 1, 100, 1, 1, null, false, null, null, null, true, false)
        {
            QuantumTravel = qt,
        };

    private static ScTelemetrySnapshot Snap(ScQuantumTravel? qt = null) => new(Ship(qt), Actor(), [], 10, T0);

    [Fact]
    public void Location_destination_and_handle_come_from_telemetry_before_the_log()
    {
        var session = Session(new LocationChanged(T0, "Area18"), new QuantumTargetSelected(T0, "Stanton1_Hurston", null));
        var qt = new ScQuantumTravel(ScQuantumState.Traveling, 1, 1, new ScLocationName("Stanton2", "Crusader"), 30, 1e9);

        var p = ScDiscordPresenceMapper.Map(Snap(qt), session, ScPresencePrivacy.Default)!;

        Assert.Equal("Quantum to Crusader", p.Details);
        Assert.Equal("Cutlass Black", p.State);
        Assert.Contains(p.Buttons, b => b.Url.EndsWith("/Telemetry_Name", StringComparison.Ordinal));
    }

    [Fact]
    public void An_idle_drive_means_no_destination_even_when_the_log_still_has_one()
    {
        var session = Session(new QuantumTargetSelected(T0, "Stanton1_Hurston", null));
        var p = ScDiscordPresenceMapper.Map(Snap(new ScQuantumTravel(ScQuantumState.Idle, 0, 0, null, null, null)), session, ScPresencePrivacy.Default)!;
        Assert.Equal("Flying around New Babbage", p.Details);
    }

    [Fact]
    public void Hiding_the_location_still_hides_telemetry_places()
    {
        var qt = new ScQuantumTravel(ScQuantumState.Traveling, 1, 1, new ScLocationName("Stanton2", "Crusader"), 30, 1e9);
        var p = ScDiscordPresenceMapper.Map(Snap(qt), Session(), NoLocation)!;

        Assert.Equal(ScDiscordPresenceMapper.HiddenQuantum, p.Details);
        var text = $"{p.State} {p.Details}";
        Assert.DoesNotContain("Babbage", text);
        Assert.DoesNotContain("microTech", text);
        Assert.DoesNotContain("Crusader", text);
    }

    // --- #42: how exactly the place is said. The names are examples, not captured telemetry.

    private static readonly string[] Levski = ["Nyx", "Delamar", "Levski"];
    private static readonly string[] Pyro = ["Pyro", "Pyro V", "Ignis", "Ashland"];

    private enum Doing { Flying, Landed, OnFoot }

    private static ScTelemetrySnapshot At(Doing doing, string[] places, bool armistice = false, string? jurisdiction = null)
        => new(doing == Doing.OnFoot ? null : Ship(null) with { IsLanded = doing == Doing.Landed },
            Actor() with
            {
                Location = new ScLocation([.. places.Select(p => new ScLocationName("id", p))],
                    jurisdiction is null ? null : new ScLocationName(jurisdiction, jurisdiction), armistice),
            }, [], 10, T0);

    private static string Details(ScTelemetrySnapshot snap, DiscordLocationDetail detail, StarCitizenSession? session = null)
        => ScDiscordPresenceMapper.Map(snap, session, new ScPresencePrivacy(detail, ShowHandle: false))!.Details!;

    [Theory]
    [InlineData(DiscordLocationDetail.Off, "Docked", "Landed", "Flying around", "On foot")]
    [InlineData(DiscordLocationDetail.StarSystem, "Docked in Nyx", "Landed in Nyx", "Flying around in Pyro", "On foot in Nyx")]
    [InlineData(DiscordLocationDetail.Planet, "Docked at Delamar", "Landed at Delamar", "Flying around Pyro V", "On foot at Delamar")]
    [InlineData(DiscordLocationDetail.ExactPlace, "Docked in Levski", "Landed in Levski", "Flying around Ashland", "On foot in Levski")]
    public void Each_level_says_the_place_as_exactly_as_chosen(DiscordLocationDetail detail, string docked, string landed, string flying, string onFoot)
    {
        Assert.Equal(docked, Details(At(Doing.Landed, Levski, armistice: true), detail));
        Assert.Equal(landed, Details(At(Doing.Landed, Levski), detail));
        Assert.Equal(flying, Details(At(Doing.Flying, Pyro), detail));
        Assert.Equal(flying, Details(At(Doing.Flying, Pyro, armistice: true), detail));   // an armistice zone alone is not docked
        Assert.Equal(onFoot, Details(At(Doing.OnFoot, Levski, armistice: true), detail));
    }

    [Theory]
    [InlineData(DiscordLocationDetail.StarSystem, new string[0], "Docked")]
    [InlineData(DiscordLocationDetail.Planet, new string[0], "Docked")]
    [InlineData(DiscordLocationDetail.ExactPlace, new string[0], "Docked")]
    [InlineData(DiscordLocationDetail.Planet, new[] { "Nyx" }, "Docked in Nyx")]
    [InlineData(DiscordLocationDetail.ExactPlace, new[] { "Nyx" }, "Docked in Nyx")]
    [InlineData(DiscordLocationDetail.ExactPlace, new[] { "Nyx", "Delamar" }, "Docked at Delamar")]
    [InlineData(DiscordLocationDetail.StarSystem, new[] { " ", "Delamar" }, "Docked")]
    [InlineData(DiscordLocationDetail.Planet, new[] { "Nyx", " ", "Levski" }, "Docked in Nyx")]
    [InlineData(DiscordLocationDetail.ExactPlace, new[] { "Nyx", "Delamar", "" }, "Docked at Delamar")]
    public void A_short_or_blank_hierarchy_uses_the_last_name_it_has_within_the_level(DiscordLocationDetail detail, string[] places, string expected)
    {
        var snap = At(Doing.Landed, places, armistice: true);
        snap = snap with { Actor = snap.Actor! with { Location = snap.Actor.Location! with { Hierarchy = [.. places.Select(p => new ScLocationName("", p))] } } };

        Assert.Equal(expected, Details(snap, detail));
    }

    /// <summary>Every text of the presence, at every level, against every name deeper than it.</summary>
    [Fact]
    public void No_level_sends_a_more_specific_name_than_chosen()
    {
        var qt = new ScQuantumTravel(ScQuantumState.Traveling, 1, 1, new ScLocationName("Destination", "Destination"), 30, 1e9);
        var session = Session(new LocationChanged(T0, "LogPlace"), new JurisdictionEntered(T0, "LogLaw"), new QuantumTargetSelected(T0, "LogTarget", null));
        string[] names = ["Level0", "Level1", "Level2", "Level3"];

        foreach (var detail in new[] { DiscordLocationDetail.Off, DiscordLocationDetail.StarSystem, DiscordLocationDetail.Planet })
        foreach (var doing in Enum.GetValues<Doing>())
        foreach (var travel in new[] { null, qt })
        foreach (var armistice in new[] { true, false })
        {
            var snap = At(doing, names, armistice, jurisdiction: "Law");
            snap = snap with { Vehicle = snap.Vehicle is null ? null : snap.Vehicle with { QuantumTravel = travel } };
            foreach (var picture in new[] { snap, null })
            {
                var text = System.Text.Json.JsonSerializer.Serialize(ScDiscordPresenceMapper.Map(picture, session, new ScPresencePrivacy(detail, ShowHandle: true)));
                foreach (var hidden in names.Skip((int)detail).Concat(["Destination", "Law", "LogPlace", "LogTarget"]))
                    Assert.DoesNotContain(hidden, text);
            }
        }
    }

    [Theory]
    [InlineData(DiscordLocationDetail.Off, "In quantum travel")]
    [InlineData(DiscordLocationDetail.StarSystem, "In quantum travel")]
    [InlineData(DiscordLocationDetail.Planet, "In quantum travel")]
    [InlineData(DiscordLocationDetail.ExactPlace, "Quantum to Crusader")]
    public void The_quantum_destination_is_named_only_at_the_exact_place(DiscordLocationDetail detail, string expected)
    {
        var qt = new ScQuantumTravel(ScQuantumState.Traveling, 1, 1, new ScLocationName("Stanton2", "Crusader"), 30, 1e9);
        Assert.Equal(expected, Details(Snap(qt), detail));
    }

    [Fact]
    public void The_jurisdiction_stands_in_only_at_the_exact_place_and_only_without_a_named_place()
    {
        var unnamed = At(Doing.Flying, [], jurisdiction: "Crusader Industries");
        Assert.Equal("Flying around in Crusader Industries", Details(unnamed, DiscordLocationDetail.ExactPlace));
        Assert.Equal("Flying around", Details(unnamed, DiscordLocationDetail.Planet));
        Assert.Equal("Flying around Ashland", Details(At(Doing.Flying, Pyro, jurisdiction: "UEE"), DiscordLocationDetail.ExactPlace));

        // Live telemetry that names none means there is none, whatever the log said last.
        var log = Session(new JurisdictionEntered(T0, "microTech"));
        Assert.Equal("Flying around", Details(At(Doing.Flying, []), DiscordLocationDetail.ExactPlace, log));
    }

    [Fact]
    public void The_armistice_zone_of_the_log_counts_only_without_telemetrys_own()
    {
        var log = Session(new ArmisticeChanged(T0, true));
        Assert.Equal("Landed", Details(At(Doing.Landed, []), DiscordLocationDetail.Off, log));

        var unknown = At(Doing.Landed, []);
        unknown = unknown with { Actor = unknown.Actor! with { Location = null } };
        Assert.Equal("Docked", Details(unknown, DiscordLocationDetail.Off, log));
        Assert.Equal("Landed", Details(unknown, DiscordLocationDetail.Off));
    }

    /// <summary>In the menu the last frame's ship and place, and the log's, can still be around.</summary>
    [Theory]
    [InlineData(ScGameState.FrontEnd, "In the menu")]
    [InlineData(ScGameState.Loading, "Loading")]
    public void In_the_menu_no_ship_or_place_is_shown(ScGameState state, string expected)
    {
        var snap = At(Doing.Landed, Levski, armistice: true) with { Game = new ScGameInfo(state, false, null) };
        var log = Session(new ShipControlChanged(T0, "DRAK_Cutlass_Black_123456789", Boarded: true), new QuantumTargetSelected(T0, "Stanton1_Hurston", null));

        var p = ScDiscordPresenceMapper.Map(snap, log, ScPresencePrivacy.Default)!;
        Assert.Equal(expected, p.Details);
        Assert.Null(p.State);
        Assert.Null(p.SmallImageKey);

        log.Apply(new PartyChanged(T0, PartyChange.Created));
        Assert.Equal("In a party", ScDiscordPresenceMapper.Map(snap, log, ScPresencePrivacy.Default)!.State);
    }
}
