using OrbitOS.App.Services;
using OrbitOS.App.Settings;
using SignalThread.Orbit.GameLog;
using SignalThread.Orbit.Telemetry;

namespace OrbitOS.App.Tests;

public class ScDiscordPresenceMapperTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 20, 0, 0, TimeSpan.Zero);
    private static readonly ScPresencePrivacy All = ScPresencePrivacy.Default;
    private static readonly ScPresencePrivacy NoLocation = new(DiscordLocationDetail.Off, ShowHandle: true);
    private static readonly ScPresencePrivacy NoCommander = new(DiscordLocationDetail.ExactPlace, ShowHandle: false);

    private static StarCitizenSession Session(params GameLogEvent[] events)
    {
        var s = new StarCitizenSession();
        s.Apply(new LogStarted(T0));
        s.Apply(new PlayerLoggedIn(T0, "Test_Pilot"));
        s.Apply(new EnteredUniverse(T0.AddMinutes(1)));
        foreach (var e in events) s.Apply(e);
        return s;
    }

    private static ScVehicle Vehicle(string name = "Cutlass Black", string cls = "DRAK_Cutlass_Black", bool landed = false) =>
        new(name, cls, "Drake", "Ship", 1, 1, 100, 1, 1, 0, landed, null, null, null, true, false);

    private static ScActor Actor(long balance = 0) =>
        new(null, null, null, null, null, 70, 1, "OnFoot", "", "", balance, 20, true);

    private static ScTelemetrySnapshot Snapshot(ScVehicle? vehicle = null, ScActor? actor = null, long frames = 10) =>
        new(vehicle, actor ?? Actor(), [], frames, T0);

    [Fact]
    public void No_live_telemetry_and_not_in_the_universe_shows_nothing()
    {
        Assert.Null(ScDiscordPresenceMapper.Map(null, null, All));
        Assert.Null(ScDiscordPresenceMapper.Map(ScTelemetrySnapshot.Empty, null, All));

        var closed = Session(new GameQuit(T0.AddHours(1), "quit"));
        Assert.Null(ScDiscordPresenceMapper.Map(null, closed, All));
    }

    [Fact]
    public void Piloting_from_the_log_shows_the_ship_and_the_session_start()
    {
        var s = Session(new ShipControlChanged(T0.AddMinutes(2), "DRAK_Cutlass_Black_123456789", Boarded: true));

        var p = ScDiscordPresenceMapper.Map(null, s, All)!;

        Assert.Equal("Flying around", p.Details);
        Assert.Equal("Drake Cutlass Black", p.State);
        Assert.Equal(T0, p.StartedAt);
        Assert.Equal("orbitos_logo", p.LargeImageKey);
        Assert.Equal("cruising", p.SmallImageKey);
        Assert.Equal(ScDiscordPresenceMapper.GameName, p.LargeImageText);
    }

    [Fact]
    public void Live_telemetry_vehicle_wins_and_landed_is_said()
    {
        var p = ScDiscordPresenceMapper.Map(Snapshot(Vehicle(landed: true)), Session(), All)!;

        Assert.Equal("Landed", p.Details);
        Assert.Equal("Cutlass Black", p.State);
    }

    [Fact]
    public void Telemetry_with_only_a_class_name_uses_the_tidied_class()
    {
        var p = ScDiscordPresenceMapper.Map(Snapshot(Vehicle(name: "", cls: "AEGS_Gladius")), null, All)!;

        Assert.Equal("Aegis Gladius", p.State);
        Assert.Null(p.StartedAt);   // no log, no session start
    }

    [Fact]
    public void Out_of_any_vehicle_is_on_foot()
    {
        var p = ScDiscordPresenceMapper.Map(Snapshot(), Session(), All)!;

        Assert.Equal(ScDiscordPresenceMapper.OnFoot, p.Details);
        Assert.Null(p.SmallImageKey);
    }

    [Fact]
    public void Quantum_travel_names_the_destination()
    {
        var s = Session(new QuantumTargetSelected(T0.AddMinutes(3), "Stanton1_Hurston", "DRAK_Cutlass_Black"));

        var p = ScDiscordPresenceMapper.Map(null, s, All)!;

        Assert.Equal("Quantum to Stanton1 Hurston", p.Details);
    }

    [Fact]
    public void State_carries_the_ship_and_the_party_size()
    {
        var s = Session(
            new ShipControlChanged(T0.AddMinutes(2), "DRAK_Cutlass_Black_123456789", Boarded: true),
            new PartyMemberChanged(T0.AddMinutes(2), "Friend_One", true),
            new PartyMemberChanged(T0.AddMinutes(2), "Friend_Two", true));

        var p = ScDiscordPresenceMapper.Map(null, s, All)!;

        Assert.Equal("Drake Cutlass Black · In a party with 2+ others", p.State);
        Assert.DoesNotContain("Friend", p.State);   // party members are counted, never named
    }

    [Fact]
    public void A_party_without_known_members_is_still_shown()
    {
        var s = Session(new PartyChanged(T0.AddMinutes(2), PartyChange.Created));

        Assert.Equal("In a party", ScDiscordPresenceMapper.Map(null, s, All)!.State);
    }

    /// <summary>The log's last location is where an inventory was last opened: stale once the player has left.</summary>
    [Fact]
    public void The_last_location_in_the_log_is_never_shown()
    {
        var s = Session(new JurisdictionEntered(T0, "microTech"), new LocationChanged(T0, "New_Babbage"),
            new ShipControlChanged(T0, "DRAK_Cutlass_Black_123456789", Boarded: true));

        var p = ScDiscordPresenceMapper.Map(null, s, All)!;

        Assert.Equal("Flying around in microTech", p.Details);
        Assert.Equal("Drake Cutlass Black", p.State);
    }

    [Fact]
    public void Nothing_known_reads_in_the_verse()
    {
        Assert.Equal(ScDiscordPresenceMapper.InTheVerse, ScDiscordPresenceMapper.Map(null, Session(), All)!.State);
    }

    [Fact]
    public void Hiding_the_location_drops_place_names_and_the_quantum_destination()
    {
        var s = Session(
            new JurisdictionEntered(T0, "microTech"),
            new LocationChanged(T0, "New_Babbage"),
            new PartyMemberChanged(T0, "Friend_One", true),
            new QuantumTargetSelected(T0, "Stanton1_Hurston", null));

        var p = ScDiscordPresenceMapper.Map(null, s, NoLocation)!;

        Assert.Equal(ScDiscordPresenceMapper.HiddenQuantum, p.Details);
        Assert.Equal("In a party with 1+ other", p.State);
        var text = $"{p.State} {p.Details} {p.LargeImageText} {p.SmallImageText} {string.Join(' ', p.Buttons.Select(b => b.Url))}";
        Assert.DoesNotContain("microTech", text);
        Assert.DoesNotContain("Babbage", text);
        Assert.DoesNotContain("Hurston", text);
    }

    [Fact]
    public void Hiding_the_location_with_nothing_else_reads_in_the_verse()
    {
        var s = Session(new JurisdictionEntered(T0, "microTech"));

        Assert.Equal(ScDiscordPresenceMapper.InTheVerse, ScDiscordPresenceMapper.Map(null, s, NoLocation)!.State);
    }

    [Fact]
    public void The_handle_is_shown_only_as_an_rsi_profile_button_when_the_commander_is_shown()
    {
        var shown = ScDiscordPresenceMapper.Map(null, Session(), All)!;
        Assert.Contains(shown.Buttons, b => b.Url == "https://robertsspaceindustries.com/citizens/Test_Pilot");
        Assert.Contains(ScDiscordPresenceMapper.GetOrbitOSButton, shown.Buttons);

        var hidden = ScDiscordPresenceMapper.Map(null, Session(), NoCommander)!;
        Assert.Equal([ScDiscordPresenceMapper.GetOrbitOSButton], hidden.Buttons);
    }

    [Fact]
    public void Hiding_the_commander_prefers_the_class_name_over_a_possibly_custom_vehicle_name()
    {
        var snap = Snapshot(Vehicle(name: "Mona Lisa", cls: "DRAK_Cutlass_Black"));

        Assert.Equal("Mona Lisa", ScDiscordPresenceMapper.Map(snap, null, All)!.State);
        Assert.Equal("Drake Cutlass Black", ScDiscordPresenceMapper.Map(snap, null, NoCommander)!.State);
    }

    /// <summary>#26: a missing class must not bring back the name the player may have chosen.</summary>
    [Theory]
    [InlineData("", false, "Flying around")]
    [InlineData("  ", false, "Flying around")]
    [InlineData("", true, "Landed")]
    public void Hiding_the_handle_never_shows_the_vehicle_name_even_without_a_class(string cls, bool landed, string expected)
    {
        var snap = Snapshot(Vehicle(name: "SensitiveShipName", cls: cls, landed: landed));

        foreach (var session in new[] { null, Session() })
        {
            var p = ScDiscordPresenceMapper.Map(snap, session, NoCommander)!;
            Assert.Equal(expected, p.Details);
            Assert.Equal("In a vehicle", p.State);
            Assert.DoesNotContain("SensitiveShipName", System.Text.Json.JsonSerializer.Serialize(p));
        }
        Assert.Contains("SensitiveShipName", ScDiscordPresenceMapper.Map(snap, null, All)!.State);
    }

    [Fact]
    public void Without_a_class_the_ship_the_log_says_is_flown_is_named()
    {
        var s = Session(new ShipControlChanged(T0.AddMinutes(2), "DRAK_Cutlass_Black_123456789", Boarded: true));
        var snap = Snapshot(Vehicle(name: "SensitiveShipName", cls: "", landed: true));

        Assert.Equal("Drake Cutlass Black", ScDiscordPresenceMapper.Map(snap, s, NoCommander)!.State);
    }

    [Fact]
    public void A_vehicle_with_no_name_at_all_is_still_a_vehicle()
    {
        Assert.Equal("In a vehicle", ScDiscordPresenceMapper.Map(Snapshot(Vehicle(name: "", cls: "")), null, All)!.State);
    }

    [Fact]
    public void Only_a_ship_that_is_not_landed_is_marked_in_flight()
    {
        Assert.Equal("In flight", ScDiscordPresenceMapper.Map(Snapshot(Vehicle(cls: "")), null, NoCommander)!.SmallImageText);

        var landed = ScDiscordPresenceMapper.Map(Snapshot(Vehicle(cls: "", landed: true)), null, NoCommander)!;
        Assert.Null(landed.SmallImageKey);
        Assert.Null(landed.SmallImageText);
    }

    [Fact]
    public void The_balance_is_never_shown()
    {
        var p = ScDiscordPresenceMapper.Map(Snapshot(actor: Actor(balance: 1_234_567)), Session(), All)!;

        var text = $"{p.State} {p.Details} {p.LargeImageText} {p.SmallImageText}";
        Assert.DoesNotContain("1234567", text.Replace(",", "").Replace(" ", "").Replace(".", ""));
        Assert.DoesNotContain("aUEC", text);
    }

    [Fact]
    public void The_application_id_is_the_built_in_one_unless_overridden()
    {
        Assert.Equal("1585894937080365220", ScDiscordPresenceMapper.DefaultApplicationId);   // OrbitOS's own, not EDNexus's
        Assert.Equal(ScDiscordPresenceMapper.DefaultApplicationId, ScDiscordPresenceMapper.ResolveApplicationId(null));
        Assert.Equal(ScDiscordPresenceMapper.DefaultApplicationId, ScDiscordPresenceMapper.ResolveApplicationId("  "));
        Assert.Equal("123456789012345678", ScDiscordPresenceMapper.ResolveApplicationId("123456789012345678"));
    }
}

/// <summary>#384: the Star Citizen presence is opt-in (off by default) and starts with the least it can show.</summary>
public class ScDiscordPresenceOptInTests
{
    [Fact]
    public void Defaults_keep_the_presence_off()
    {
        var settings = new OrbitOSSettings();
        Assert.False(settings.Discord.Enabled);
        Assert.Equal(DiscordLocationDetail.Off, settings.Discord.LocationDetail);
        Assert.False(settings.Discord.ShowHandle);
    }

    [Fact]
    public void Privacy_is_read_from_the_saved_choices()
    {
        var discord = new OrbitOSDiscordSettings { Enabled = true, LocationDetail = DiscordLocationDetail.Planet, ShowHandle = true };
        Assert.Equal(new ScPresencePrivacy(DiscordLocationDetail.Planet, ShowHandle: true), ScPresencePrivacy.From(discord));
    }

    [Fact]
    public void A_settings_file_without_a_Discord_section_reads_off()
    {
        foreach (var json in new[] { """{ "Discord": null }""", """{ "Discord": {} }""", "{}" })
        {
            var discord = Read(json);
            Assert.False(discord.Enabled);
            Assert.Equal(DiscordLocationDetail.Off, discord.LocationDetail);
            Assert.False(discord.ShowHandle);
        }
    }

    /// <summary>
    /// A file from before the picker (#42) had both choices ticked whether or not the player ever saw them, so they
    /// count only while Discord was on.
    /// </summary>
    [Theory]
    [InlineData("""{ "Enabled": true, "ShowLocation": true, "ShowHandle": true }""", DiscordLocationDetail.ExactPlace, true)]
    [InlineData("""{ "ShowHandle": true, "ShowLocation": true, "Enabled": true }""", DiscordLocationDetail.ExactPlace, true)]
    [InlineData("""{ "Enabled": true, "ShowLocation": false, "ShowHandle": true }""", DiscordLocationDetail.Off, true)]
    [InlineData("""{ "Enabled": true, "ShowLocation": true, "ShowHandle": false }""", DiscordLocationDetail.ExactPlace, false)]
    [InlineData("""{ "Enabled": false, "ShowLocation": true, "ShowHandle": true }""", DiscordLocationDetail.Off, false)]
    [InlineData("""{ "Enabled": true }""", DiscordLocationDetail.Off, false)]
    public void An_older_file_keeps_only_what_was_being_shown(string section, DiscordLocationDetail detail, bool handle)
    {
        var discord = Read($$"""{ "Discord": {{section}} }""");
        Assert.Equal(detail, discord.LocationDetail);
        Assert.Equal(handle, discord.ShowHandle);

        // Saved in the new shape, which then stands on its own.
        var saved = Write(discord);
        Assert.DoesNotContain("ShowLocation", saved);
        var again = Read(saved);
        Assert.Equal((detail, handle), (again.LocationDetail, again.ShowHandle));
    }

    [Theory]
    [InlineData(DiscordLocationDetail.Off)]
    [InlineData(DiscordLocationDetail.StarSystem)]
    [InlineData(DiscordLocationDetail.Planet)]
    [InlineData(DiscordLocationDetail.ExactPlace)]
    public void The_choices_survive_a_save_also_while_Discord_is_off(DiscordLocationDetail detail)
    {
        foreach (var enabled in new[] { true, false })
        {
            var again = Read(Write(new OrbitOSDiscordSettings { Enabled = enabled, LocationDetail = detail, ShowHandle = true }));
            Assert.Equal((enabled, detail, true), (again.Enabled, again.LocationDetail, again.ShowHandle));
        }
    }

    [Theory]
    [InlineData("4")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("99999999999")]
    [InlineData("null")]
    [InlineData("true")]
    [InlineData("\"ExactPlace\"")]
    [InlineData("""{ "a": [3] }""")]
    public void A_broken_detail_shows_no_place_and_keeps_the_rest_of_the_file(string value)
    {
        var settings = System.Text.Json.JsonSerializer.Deserialize<OrbitOSSettings>(
            $$"""{ "Discord": { "Enabled": true, "LocationDetail": {{value}}, "ShowLocation": true, "ShowHandle": true }, "TelemetryPort": 3001 }""")!;

        Assert.Equal(DiscordLocationDetail.Off, settings.Discord.LocationDetail);   // not the old choice either
        Assert.True(settings.Discord.ShowHandle);
        Assert.Equal(3001, settings.TelemetryPort);
    }

    private static OrbitOSDiscordSettings Read(string json) => System.Text.Json.JsonSerializer.Deserialize<OrbitOSSettings>(json)!.Discord;

    private static string Write(OrbitOSDiscordSettings discord) => System.Text.Json.JsonSerializer.Serialize(new OrbitOSSettings { Discord = discord });
}
